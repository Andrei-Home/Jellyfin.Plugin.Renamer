using System.Collections.Generic;
using System.Collections.ObjectModel;

namespace Jellyfin.Plugin.Renamer.Configuration;

/// <summary>
/// XML-serializable key-value wrapper for per-library configuration persistence.
/// </summary>
public class LibrarySettingEntry
{
    /// <summary>
    /// Gets or sets the library identifier string.
    /// </summary>
    public string LibraryId { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the configuration overrides for this library.
    /// </summary>
    public LibraryConfiguration Settings { get; set; } = new();
}

/// <summary>
/// Collection adapter that synchronizes <see cref="System.Xml.Serialization.XmlSerializer"/> collection
/// additions directly into the owning <see cref="PluginConfiguration.PerLibrarySettings"/> dictionary.
/// </summary>
public class LibrarySettingXmlCollection : Collection<LibrarySettingEntry>
{
    private readonly Dictionary<string, LibraryConfiguration>? _backingDictionary;

    /// <summary>
    /// Initializes a new instance of the <see cref="LibrarySettingXmlCollection"/> class.
    /// </summary>
    public LibrarySettingXmlCollection()
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="LibrarySettingXmlCollection"/> class bound to a dictionary.
    /// </summary>
    public LibrarySettingXmlCollection(Dictionary<string, LibraryConfiguration> backingDictionary)
    {
        _backingDictionary = backingDictionary;
        foreach (var kv in backingDictionary)
        {
            Items.Add(new LibrarySettingEntry { LibraryId = kv.Key, Settings = kv.Value });
        }
    }

    /// <inheritdoc />
    protected override void InsertItem(int index, LibrarySettingEntry item)
    {
        base.InsertItem(index, item);
        if (_backingDictionary != null && item != null && !string.IsNullOrWhiteSpace(item.LibraryId))
        {
            _backingDictionary[item.LibraryId] = item.Settings ?? new LibraryConfiguration();
        }
    }
}
