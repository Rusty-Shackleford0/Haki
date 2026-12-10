namespace Haki.Contracts;

/// <summary>
/// A problem in the UIUX tool message form: "What: state. Reason. Next: step."
/// Shared by every process that reports a problem; the same words go to the Activity log.
/// </summary>
/// <param name="What">The thing affected, for example "Scanner Whacker ++".</param>
/// <param name="State">Its state, for example "not started".</param>
/// <param name="Reason">Why, in plain words.</param>
/// <param name="Next">The step the operator can take.</param>
public sealed record ToolMessage(string What, string State, string Reason, string Next);
