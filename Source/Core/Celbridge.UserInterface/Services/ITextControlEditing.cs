using Celbridge.Workspace;

namespace Celbridge.UserInterface.Services;

/// <summary>
/// The edits the application performs on the managed text control that holds the keyboard, such as a
/// dialog's field: the standard edit verbs, and the focus move that the Tab key makes. Each member
/// acts on whichever text control holds managed keyboard focus when it is called.
/// </summary>
public interface ITextControlEditing
{
    /// <summary>
    /// Whether a text editing control holds managed keyboard focus.
    /// </summary>
    bool IsTextControlFocused { get; }

    /// <summary>
    /// Whether the focused text control can perform the verb right now. False when no text control has
    /// focus.
    /// </summary>
    bool CanPerformEdit(EditIntent intent);

    /// <summary>
    /// Performs a standard edit verb on the focused text control. Returns true when it took the verb, and
    /// false for a verb it does not offer or when no text control has focus.
    /// </summary>
    bool TryPerformEdit(EditIntent intent);

    /// <summary>
    /// Moves managed keyboard focus off the focused text control to the next or previous tab stop, as a Tab
    /// press would. Returns false when no text control has focus.
    /// </summary>
    bool TryMoveFocusFromTextControl(bool backwards);
}
