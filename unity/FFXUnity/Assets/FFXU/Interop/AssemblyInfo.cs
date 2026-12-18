using System.Runtime.CompilerServices;

// Lane B543: the EditMode tests drive the state readers' buffer loop, and the save-editor self-tests (their own
// assembly, Runtime/Modding) read why a state read came back empty for their FAIL lines.
[assembly: InternalsVisibleTo("FFXU.Tests.EditMode")]
[assembly: InternalsVisibleTo("FFXU.Modding")]
