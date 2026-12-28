using CommunityToolkit.Mvvm.Input;
using MMLauncher.Core.Editor;
using MMLauncher.Core.Logging;

namespace MMLauncher.App.ViewModels;

/// <summary>
/// Copy a server's mod list, then paste it on the DAYZ EDITOR page and pick which mods go into
/// an Editor preset. The copied text is plain ("Name (58 mods, copied from MM Launcher)", then
/// "&lt;Workshop link&gt;  &lt;mod name&gt;" per line), so it can also be pasted into Discord and back.
/// </summary>
public partial class MainViewModel
{
    /// <summary>Reads text from the clipboard. Set by the window.</summary>
    public Func<Task<string?>>? ReadClipboard { get; set; }
    /// <summary>Shows the picker; true if the player clicked Add. Set by the window.</summary>
    public Func<ModPickerViewModel, Task<bool>>? OpenModPicker { get; set; }

    /// <summary>Server panel "Copy list": the server's mods, in load order, as text on the clipboard.</summary>
    [RelayCommand]
    private async Task CopyServerModsAsync()
    {
        if (SelectedServer is not { } s || CopyToClipboard == null) return;
        var mods = s.Mods.Where(m => m.WorkshopId != 0).Select(m => new PresetMod { Id = m.WorkshopId, Name = m.Name }).ToList();
        if (mods.Count == 0) { StatusMessage = "This server has no Workshop mods to copy."; return; }
        await CopyToClipboard(PresetFormat.ToText(s.Name, mods));
        StatusMessage = $"Copied {mods.Count} mods. Paste list on DAYZ EDITOR";
        Log.Info($"Copied {s.Name}'s mod list ({mods.Count} mods).");
    }

    /// <summary>DAYZ EDITOR "Paste list…": reads a copied list from the clipboard and opens the picker.</summary>
    [RelayCommand]
    private async Task PasteModListAsync()
    {
        if (ReadClipboard == null) return;
        string? text;
        try { text = await ReadClipboard(); }
        catch (Exception ex) { ShowResult(false, "Couldn't read the clipboard", ex.Message); return; }
        var list = PresetFormat.ParseList(text ?? "", "Pasted list");
        if (list.Mods.Count == 0)
        {
            Log.Info($"Paste list: the clipboard held {(text ?? "").Length} characters and no Workshop mods.");
            ShowResult(false, "No mods to paste", "The clipboard doesn't hold any Workshop mods. Click Copy list on a server's mod list first (or copy Workshop links or IDs from anywhere), then Paste list here. You can also paste the list into the box under ADD MODS.");
            return;
        }
        await PickIntoPresetAsync(list);
    }

    /// <summary>Opens the picker for a list of mods and adds the ticked ones to a preset.</summary>
    private async Task PickIntoPresetAsync(EditorPreset list)
    {
        if (OpenModPicker == null) return;
        DetectSteam();
        var editorIds = DayZEditor.Required.Select(m => m.Id).ToHashSet();

        // Names (a list of bare links has none) and sizes, from the Workshop; the list still opens without them.
        var details = new Dictionary<ulong, Core.Steam.WorkshopItem>();
        try
        {
            var ids = list.Mods.Select(m => m.Id).ToList();
            foreach (var (id, item) in await _service.Workshop.GetDetailsAsync(ids)) details[id] = item;
        }
        catch (Exception ex) { Log.Warn("Workshop lookup for a pasted mod list failed: " + ex.Message); }

        var mods = list.Mods.Select(m =>
        {
            var d = details.GetValueOrDefault(m.Id);
            bool hasName = m.Name.Length > 0 && m.Name != m.Id.ToString();
            return new PickMod
            {
                Id = m.Id,
                Name = hasName ? m.Name : d?.Title is { Length: > 0 } t ? t : m.Id.ToString(),
                SizeBytes = d?.SizeBytes ?? 0,
                Downloaded = _steam == null ? null : _steam.Mods.ContainsKey(m.Id),
                AlwaysLoaded = editorIds.Contains(m.Id),
            };
        }).ToList();

        var editable = _presetStore.Presets.ToList();
        var picker = new ModPickerViewModel(list.Name, mods, editable, SelectedPreset is { Shared: false } cur ? cur : null);
        if (!await OpenModPicker(picker)) return;

        var picked = picker.Picked;
        var target = picker.SelectedTarget.Preset;
        if (target == null)
        {
            target = new EditorPreset { Name = UniqueName(picker.NewPresetName) };
            _presetStore.Presets.Add(target);
            SavePresets();
            RebuildPresetList(target);
        }
        else if (!ReferenceEquals(SelectedPreset, target)) RebuildPresetList(target);
        int added = AddToPreset(target, picked);
        int missing = picked.Count(m => _steam?.Mods.ContainsKey(m.Id) == false);
        Page = "editor";
        StatusMessage = added == 1 ? $"Added 1 mod to {target.Name}" : $"Added {added} mods to {target.Name}";
        EditorNote = missing == 0 ? "" : missing == 1 ? "1 of them isn't downloaded yet; Update mods or Start the editor downloads it." : $"{missing} of them aren't downloaded yet; Update mods or Start the editor downloads them.";
        Log.Info($"Picked {added} of {list.Mods.Count} mods from \"{list.Name}\" into editor preset {target.Name}.");
    }
}
