namespace QPortico.Ui.Tests;

/// <summary>
/// Tests that change what all windows share. They run when no other test does: the steps of two tests can take turns on
/// the UI thread, also between the constructor of a test and its method.
/// </summary>
[CollectionDefinition(nameof(WholeProgram), DisableParallelization = true)]
public sealed class WholeProgram;
