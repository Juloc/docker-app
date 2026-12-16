using Base.Core;

namespace Base.Web;

/// <summary>
/// One step of the guided setup an app declares (<see cref="BaseAppOptions.Setup"/>, decision 796): the first administrator is led through the steps at <c>/setup/steps</c>, may skip those that allow it and comes back to them later.
/// </summary>
/// <param name="Key">Lower-case letters, digits and dashes; unique among the steps. It is what the stored state and the address <c>?step=</c> name.</param>
/// <param name="Title">The heading of the step.</param>
/// <param name="Text">What the step is for, one or two sentences; null for none.</param>
/// <param name="Link">The page of the app where the work is done: a path of this server (it starts with one slash).</param>
/// <param name="MaySkip">Whether the administrator may put the step off ("Überspringen"); a step that must be done says false.</param>
/// <param name="Done">The live check: true when the work of the step is done. It runs the app's own services through <see cref="PlatformCall"/> (as the system, read only in spirit), is asked again at every press of "Erledigt, weiter" and for the banner; a throw counts as not done.</param>
public sealed record SetupStep(string Key, Localized Title, Localized? Text, string Link, bool MaySkip, Func<PlatformCall, ValueTask<bool>> Done);
