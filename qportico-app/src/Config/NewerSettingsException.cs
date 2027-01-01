namespace QPortico.App.Config;

/// <summary>A newer version of the program wrote the file.</summary>
internal sealed class NewerSettingsException()
    : IOException("a newer version of QPortico wrote it");
