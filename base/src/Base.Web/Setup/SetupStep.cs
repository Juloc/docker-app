using Base.Core;

namespace Base.Web;

/// <summary>Who a step of the guided setup is for.</summary>
public enum SetupScope
{
    /// <summary>Once per installation, for whoever holds <c>base.settings</c> (the administrator); its state is the installation setting <c>base.setup</c>.</summary>
    App,

    /// <summary>For each person who holds the step's <see cref="SetupStep.Permission"/>; its state is the person's own setting <c>base.setup</c>, so two people never share a mark.</summary>
    Person,
}

/// <summary>
/// One step of the guided setup an app declares (<see cref="BaseAppOptions.Setup"/>, decisions 796 and 797): the person is led through the steps at <c>/setup/steps</c>, may skip those that allow it and comes back to them later.
/// </summary>
/// <param name="Key">Lower-case letters, digits and dashes; unique among all steps. It is what the stored state, the address <c>?step=</c> and <c>?setup=</c> name.</param>
/// <param name="Title">The heading of the step.</param>
/// <param name="Text">What the step is for, one or two sentences; null for none.</param>
/// <param name="Link">The page of the app where the work is done: a path of this server (it starts with one slash). The frame adds <c>setup=&lt;key&gt;</c> to it, so that page can show the way back (<see cref="SetupFrame"/>).</param>
/// <param name="MaySkip">Whether the person may put the step off ("Überspringen"); such a step is also optional: it does not hold the setup open. A step that must be done says false.</param>
/// <param name="Done">The live check: true when the work of the step is done. It runs the app's own services through <see cref="SetupCall"/>, is asked again at every "Erledigt, weiter" and for the banner; a throw counts as not done. Null: the person confirms the step by pressing "Erledigt, weiter" (stored as confirmed in the state).</param>
public sealed record SetupStep(string Key, Localized Title, Localized? Text, string Link, bool MaySkip, Func<SetupCall, ValueTask<bool>>? Done = null)
{
    /// <summary><see cref="SetupScope.App"/> (the default) or <see cref="SetupScope.Person"/>.</summary>
    public SetupScope Scope { get; init; } = SetupScope.App;

    /// <summary>For a Person step: the permission a person needs to get it (a name of the app's permissions); null is any signed-in person (<c>session</c>). Not for an App step, which is for whoever holds <c>base.settings</c>.</summary>
    public string? Permission { get; init; }

    /// <summary>Optional live question: false means the step is not shown and not counted for this person (or this installation) now, for example because of a choice made in an earlier step. It is asked again at every look and runs like <see cref="Done"/>; a throw counts as "does not apply".</summary>
    public Func<SetupCall, ValueTask<bool>>? Applies { get; init; }

    /// <summary>The step's page has a form of its own whose save is the step's "weiter": it leads on with <see cref="SetupFrame.AfterStep"/>. The frame then shows no "Erledigt, weiter" of its own, neither on that page nor on the step's card (one button per step).</summary>
    public bool HasForm { get; init; }
}
