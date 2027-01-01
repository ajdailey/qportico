namespace QPortico.App.Hosts;

/// <summary>A host of the user's list.</summary>
/// <param name="Id">Never changes, so a tab or a recent host finds it under a new name.</param>
/// <param name="Name">The name in the list.</param>
/// <param name="Address">The host name or address as typed; the configuration file can give it another one.</param>
public sealed record SavedHost(string Id, string Name, string Address)
{
    /// <summary>Its group; null for none.</summary>
    public string? GroupId { get; init; }

    /// <summary>Whether it also shows at the top.</summary>
    public bool IsFavorite { get; init; }

    /// <summary>What it states itself.</summary>
    public HostSettings Settings { get; init; } = new();

    /// <summary>What is wrong with its entry. <see cref="HostList.FlawsOf"/> adds what is wrong with its group.</summary>
    public HostFlaws Flaws { get; init; }

    /// <summary>The keys of a newer version.</summary>
    internal KeptKeys Kept { get; init; }

    /// <summary>The entry as it is in the file while it has a flaw: it goes back unchanged until the user saves it.</summary>
    internal string? Entry { get; init; }

    /// <summary>Returns the id: names and users do not belong into the log.</summary>
    public override string ToString() => Id;
}

/// <summary>Hosts that stand together and can have settings in common.</summary>
/// <param name="Id">Never changes.</param>
/// <param name="Name">The name in the list.</param>
public sealed record HostGroup(string Id, string Name)
{
    /// <summary>What its hosts use unless they state it themselves.</summary>
    public HostSettings Settings { get; init; } = new();

    /// <summary>What is wrong with its entry.</summary>
    public HostFlaws Flaws { get; init; }

    /// <summary>The keys of a newer version.</summary>
    internal KeptKeys Kept { get; init; }

    /// <inheritdoc cref="SavedHost.Entry"/>
    internal string? Entry { get; init; }

    /// <summary>Returns the id.</summary>
    public override string ToString() => Id;
}
