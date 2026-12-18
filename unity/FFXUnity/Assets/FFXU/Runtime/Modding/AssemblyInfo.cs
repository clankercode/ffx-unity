using System.Runtime.CompilerServices;

// Lane B543: the EditMode tests step the save-editor self-tests' read helper (SaveEditorRead) and name the stepper's
// frames; the save-editor self-tests read why a state read came back empty for their FAIL lines.
[assembly: InternalsVisibleTo("FFXU.Tests.EditMode")]
