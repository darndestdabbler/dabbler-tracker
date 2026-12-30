namespace Dabbler.Tracker.Domain.Forms;

/// <summary>What the answers to a form are for.</summary>
public enum FormPurpose
{
    /// <summary>To submit an issue or a requirement.</summary>
    Intake,

    /// <summary>To refine an item before it is developed.</summary>
    Clarify,

    /// <summary>To say whether what was built works.</summary>
    Verify
}
