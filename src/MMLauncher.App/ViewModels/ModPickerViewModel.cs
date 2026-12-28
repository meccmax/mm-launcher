using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MMLauncher.Core.Editor;

namespace MMLauncher.App.ViewModels;

/// <summary>One mod in the picker.</summary>
public sealed partial class PickMod : ObservableObject
{
    public ulong Id { get; init; }
    public string Name { get; init; } = "";
    public long SizeBytes { get; init; }
    /// <summary>True/false when Steam was found; null when it's unknown.</summary>
    public bool? Downloaded { get; init; }
    /// <summary>CF, Dabs Framework and the DayZ Editor: always loaded by the Editor, so not picked.</summary>
    public bool AlwaysLoaded { get; init; }

    [ObservableProperty] private bool _selected;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(RowOpacity))] private bool _canPick = true;
    /// <summary>Rows that can't be picked (always loaded, or already in the preset) are greyed out.</summary>
    public double RowOpacity => CanPick ? 1.0 : 0.45;
    [ObservableProperty] private string _note = "";

    public string IdText => Id.ToString();
    partial void OnSelectedChanged(bool value) => SelectionChanged?.Invoke();
    internal Action? SelectionChanged;
}

/// <summary>A preset the picked mods can go into (null = a new preset).</summary>
public sealed record PickTarget(string Label, EditorPreset? Preset);

/// <summary>
/// "Pick mods": shows a copied or pasted mod list (from a server's Copy list, a Discord message,
/// a text of Workshop links…) with a tick box per mod, so only the wanted ones go into an
/// Editor preset.
/// </summary>
public sealed partial class ModPickerViewModel : ObservableObject
{
    public ModPickerViewModel(string listName, IReadOnlyList<PickMod> mods, IReadOnlyList<EditorPreset> editable, EditorPreset? current)
    {
        ListName = listName;
        All = mods;
        foreach (var m in mods) m.SelectionChanged = Refresh;
        Targets = [new PickTarget("A new preset", null), .. editable.Select(p => new PickTarget(p.Name, p))];
        _selectedTarget = Targets.FirstOrDefault(t => t.Preset != null && ReferenceEquals(t.Preset, current)) ?? Targets[0];
        _newPresetName = listName;
        ApplyTarget();
        ApplyFilter();
    }

    public string ListName { get; }
    public string Heading => $"Pick mods from {ListName}";
    public IReadOnlyList<PickMod> All { get; }
    public ObservableCollection<PickMod> Shown { get; } = [];
    public IReadOnlyList<PickTarget> Targets { get; }

    [ObservableProperty] private string _filter = "";
    [ObservableProperty] private PickTarget _selectedTarget;
    [ObservableProperty] private string _newPresetName;

    public bool IsNewTarget => SelectedTarget.Preset == null;
    public int PickedCount => All.Count(m => m.Selected && m.CanPick);
    public bool CanAdd => PickedCount > 0 && (!IsNewTarget || NewPresetName.Trim().Length > 0);
    public string AddText => PickedCount == 1 ? "Add 1 mod" : $"Add {PickedCount} mods";

    public string Summary
    {
        get
        {
            var picked = All.Where(m => m.Selected && m.CanPick).ToList();
            var toDownload = picked.Where(m => m.Downloaded == false).ToList();
            long bytes = toDownload.Sum(m => m.SizeBytes);
            var text = $"{picked.Count} of {All.Count(m => m.CanPick)} picked";
            if (toDownload.Count > 0)
                text += $"  ·  {toDownload.Count} to download" + (bytes > 0 ? $" ({Format.Size(bytes)})" : "");
            return text;
        }
    }

    public bool Confirmed { get; private set; }
    public List<PresetMod> Picked => All.Where(m => m.Selected && m.CanPick).Select(m => new PresetMod { Id = m.Id, Name = m.Name }).ToList();

    partial void OnFilterChanged(string value) => ApplyFilter();
    partial void OnSelectedTargetChanged(PickTarget value) { ApplyTarget(); Refresh(); }
    partial void OnNewPresetNameChanged(string value) => Refresh();

    /// <summary>Mods already in the chosen preset (and the Editor's own three) can't be picked again.</summary>
    private void ApplyTarget()
    {
        var have = SelectedTarget.Preset is { } p ? DayZEditor.LoadOrder(p).Select(m => m.Id).ToHashSet() : [];
        foreach (var m in All)
        {
            m.CanPick = !m.AlwaysLoaded && !have.Contains(m.Id);
            if (!m.CanPick) m.Selected = false;
            m.Note = m.AlwaysLoaded ? "always loaded by the Editor"
                : have.Contains(m.Id) ? "already in this preset"
                : m.Downloaded == true ? "downloaded" + (m.SizeBytes > 0 ? $" · {Format.Size(m.SizeBytes)}" : "")
                : m.Downloaded == false ? "not downloaded" + (m.SizeBytes > 0 ? $" · {Format.Size(m.SizeBytes)}" : "")
                : m.SizeBytes > 0 ? Format.Size(m.SizeBytes) : "";
        }
        OnPropertyChanged(nameof(IsNewTarget));
    }

    private void ApplyFilter()
    {
        var words = Filter.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        Shown.Clear();
        foreach (var m in All.Where(m => words.All(w => m.Name.Contains(w, StringComparison.OrdinalIgnoreCase) || m.IdText.StartsWith(w))))
            Shown.Add(m);
    }

    private void Refresh()
    {
        foreach (var n in new[] { nameof(PickedCount), nameof(CanAdd), nameof(AddText), nameof(Summary) }) OnPropertyChanged(n);
    }

    /// <summary>Ticks every mod shown (after the search), or unticks them.</summary>
    [RelayCommand] private void SelectShown() { foreach (var m in Shown.Where(m => m.CanPick)) m.Selected = true; }
    [RelayCommand] private void SelectNone() { foreach (var m in Shown) m.Selected = false; }

    public void Confirm() => Confirmed = CanAdd;
}
