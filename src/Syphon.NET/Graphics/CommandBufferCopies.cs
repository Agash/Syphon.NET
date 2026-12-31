namespace Syphon.NET.Graphics;

/// <summary>The two ways a frame is copied on the GPU: as it is, and with its rows reversed.</summary>
internal static class CommandBufferCopies
{
    // SAFETY: the shader's bounds are a local array of exactly the length passed with it, and Metal copies them before
    // the call returns.
    private const string FlipKernel = "syphon_flip_copy";

    private const string FlipSource = """
        #include <metal_stdlib>
        using namespace metal;

        kernel void syphon_flip_copy(
            texture2d<half, access::read> source [[texture(0)]],
            texture2d<half, access::write> destination [[texture(1)]],
            constant uint4& region [[buffer(0)]],
            uint2 position [[thread_position_in_grid]])
        {
            if (position.x >= region.z || position.y >= region.w)
            {
                return;
            }

            uint2 from = uint2(region.x + position.x, region.y + region.w - 1 - position.y);
            destination.write(source.read(from), position);
        }
        """;

    private static readonly Lock _gate = new();

    // One per GPU; a process sees the same few devices for as long as it runs.
    private static readonly Dictionary<nint, IMTLComputePipelineState> _flipPipelines = [];

    extension(IMTLCommandBuffer commands)
    {
        public void CopyRegion(IMTLTexture source, MTLRegion region, IMTLTexture destination)
        {
            using IMTLBlitCommandEncoder blit = commands.BlitCommandEncoder
                ?? throw new SyphonException("The command buffer gave no blit encoder.");
            blit.CopyFromTexture(
                source,
                0,
                0,
                region.Origin,
                region.Size,
                destination,
                0,
                0,
                new MTLOrigin(0, 0, 0)
            );
            blit.EndEncoding();
        }

        /// <summary>
        /// Copies with the rows reversed, as the Syphon framework's Metal server does for a flipped frame. A blit cannot
        /// flip, so this is a compute kernel, compiled once per device.
        /// </summary>
        public void CopyRegionFlipped(IMTLTexture source, MTLRegion region, IMTLTexture destination)
        {
            if (!source.Usage.HasFlag(MTLTextureUsage.ShaderRead))
            {
                throw new ArgumentException(
                    "A flipped frame is copied by a shader, which needs a texture made with MTLTextureUsage.ShaderRead.",
                    nameof(source)
                );
            }

            IMTLComputePipelineState pipeline = FlipPipeline(source.Device);
            using IMTLComputeCommandEncoder encoder = commands.ComputeCommandEncoder
                ?? throw new SyphonException("The command buffer gave no compute encoder.");
            encoder.SetComputePipelineState(pipeline);
            encoder.SetTexture(source, 0);
            encoder.SetTexture(destination, 1);
            ReadOnlySpan<uint> bounds =
            [
                (uint)region.Origin.X,
                (uint)region.Origin.Y,
                (uint)region.Size.Width,
                (uint)region.Size.Height,
            ];
            unsafe
            {
                fixed (uint* data = bounds)
                {
                    encoder.SetBytes((nint)data, (nuint)(bounds.Length * sizeof(uint)), 0);
                }
            }

            nint side = (nint)Math.Min(16, Math.Sqrt(pipeline.MaxTotalThreadsPerThreadgroup));
            encoder.DispatchThreadgroups(
                new MTLSize(
                    (region.Size.Width + side - 1) / side,
                    (region.Size.Height + side - 1) / side,
                    1
                ),
                new MTLSize(side, side, 1)
            );
            encoder.EndEncoding();
        }
    }

    private static IMTLComputePipelineState FlipPipeline(IMTLDevice device)
    {
        lock (_gate)
        {
            if (!_flipPipelines.TryGetValue(device.Handle, out IMTLComputePipelineState? pipeline))
            {
                pipeline = CompileFlip(device);
                _flipPipelines.Add(device.Handle, pipeline);
            }

            return pipeline;
        }
    }

    private static IMTLComputePipelineState CompileFlip(IMTLDevice device)
    {
        using MTLCompileOptions options = new();
        using IMTLLibrary? library = device.CreateLibrary(
            FlipSource,
            options,
            out NSError? compileError
        );
        using NSError? compiling = compileError;
        if (library is null)
        {
            throw new SyphonException(
                $"The flip shader did not compile: {compiling?.LocalizedDescription}"
            );
        }

        using IMTLFunction kernel = library.CreateFunction(FlipKernel)
            ?? throw new SyphonException("The flip shader has no kernel.");
        IMTLComputePipelineState? pipeline = device.CreateComputePipelineState(
            kernel,
            out NSError? error
        );
        using (error)
        {
            return pipeline
                ?? throw new SyphonException(
                    $"The flip pipeline could not be created: {error?.LocalizedDescription}"
                );
        }
    }
}
