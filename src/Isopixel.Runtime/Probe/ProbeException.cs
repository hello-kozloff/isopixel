namespace Isopixel.Runtime.Probe;

/// <summary>A probe command failed in a way the caller should read (bad argument, unknown name): the reply carries the message, the game keeps running.</summary>
public sealed class ProbeException(string message) : Exception(message);
