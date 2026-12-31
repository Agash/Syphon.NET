namespace Syphon.NET;

/// <summary>Takes a frame a client delivers.</summary>
/// <param name="frame">The frame, valid until the handler returns.</param>
public delegate void SyphonFrameHandler(in SyphonFrame frame);
