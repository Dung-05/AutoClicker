using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Windows.Input;
using AutoClicker.App.Services;
using AutoClicker.Application.Localization;
using AutoClicker.Application.Macros;
using AutoClicker.Core.Macros;

namespace AutoClicker.App.ViewModels;

public sealed class MacroLibraryViewModel : ObservableObject
{
    private readonly IMacroStore _store;
    private readonly IMacroTransferService _transfer;
    private readonly IMacroDialogService _dialogs;
    private readonly ILocalizationService _localization;
    private readonly Func<MacroDocument?> _getLatestRecording;
    private readonly Action _clearLatestRecording;
    private readonly Func<MacroDocument?> _getTimelineDocument;
    private readonly Func<Guid?> _getTimelineMacroId;
    private readonly Func<bool> _isTimelineDirty;
    private readonly Action<StoredMacro> _loadIntoTimeline;
    private readonly Action<MacroDocument, bool> _loadNewIntoTimeline;
    private readonly Action<StoredMacro> _markTimelineSaved;
    private readonly Action<string> _syncTimelineRenamed;
    private readonly Action<string, bool> _setMessage;
    private readonly Action<MacroDocument?> _onChanged;

    private readonly RelayCommand _newMacro;
    private readonly RelayCommand _loadMacro;
    private readonly RelayCommand _saveMacro;
    private readonly RelayCommand _saveAsMacro;
    private readonly RelayCommand _renameMacro;
    private readonly RelayCommand _duplicateMacro;
    private readonly RelayCommand _deleteMacro;
    private readonly RelayCommand _importJson;
    private readonly RelayCommand _exportJson;

    private string _macroName = string.Empty;
    private string _searchText = string.Empty;
    private MacroSummary? _selectedLibraryMacro;
    private bool _isLocked;

    public MacroLibraryViewModel(
        IMacroStore store,
        IMacroTransferService transfer,
        IMacroDialogService dialogs,
        ILocalizationService localization,
        Func<MacroDocument?> getLatestRecording,
        Action clearLatestRecording,
        Func<MacroDocument?> getTimelineDocument,
        Func<Guid?> getTimelineMacroId,
        Func<bool> isTimelineDirty,
        Action<StoredMacro> loadIntoTimeline,
        Action<MacroDocument, bool> loadNewIntoTimeline,
        Action<StoredMacro> markTimelineSaved,
        Action<string> syncTimelineRenamed,
        Action<string, bool> setMessage,
        Action<MacroDocument?> onChanged)
    {
        _store = store;
        _transfer = transfer;
        _dialogs = dialogs;
        _localization = localization;
        _getLatestRecording = getLatestRecording;
        _clearLatestRecording = clearLatestRecording;
        _getTimelineDocument = getTimelineDocument;
        _getTimelineMacroId = getTimelineMacroId;
        _isTimelineDirty = isTimelineDirty;
        _loadIntoTimeline = loadIntoTimeline;
        _loadNewIntoTimeline = loadNewIntoTimeline;
        _markTimelineSaved = markTimelineSaved;
        _syncTimelineRenamed = syncTimelineRenamed;
        _setMessage = setMessage;
        _onChanged = onChanged;

        LibraryMacros = [];

        _newMacro = new RelayCommand(NewMacro, () => !_isLocked);
        _loadMacro = new RelayCommand(LoadSelected, () => !_isLocked && _selectedLibraryMacro is not null);
        _saveMacro = new RelayCommand(SaveMacro, () => !_isLocked && (_getLatestRecording() is not null || _getTimelineMacroId() is not null || _getTimelineDocument() is not null));
        _saveAsMacro = new RelayCommand(SaveAsMacro, () => !_isLocked && _getTimelineDocument() is not null);
        _renameMacro = new RelayCommand(RenameSelected, () => !_isLocked && _selectedLibraryMacro is not null);
        _duplicateMacro = new RelayCommand(DuplicateSelected, () => !_isLocked && _selectedLibraryMacro is not null);
        _deleteMacro = new RelayCommand(DeleteSelected, () => !_isLocked && _selectedLibraryMacro is not null);
        _importJson = new RelayCommand(ImportJson, () => !_isLocked);
        _exportJson = new RelayCommand(ExportJson, () => !_isLocked && (_getTimelineDocument() is not null || _selectedLibraryMacro is not null));
    }

    public ObservableCollection<MacroSummary> LibraryMacros { get; }

    public ICommand NewMacroCommand => _newMacro;

    public ICommand LoadMacroCommand => _loadMacro;

    public ICommand SaveMacroCommand => _saveMacro;

    public ICommand SaveAsMacroCommand => _saveAsMacro;

    public ICommand RenameMacroCommand => _renameMacro;

    public ICommand DuplicateMacroCommand => _duplicateMacro;

    public ICommand DeleteMacroCommand => _deleteMacro;

    public ICommand ImportJsonCommand => _importJson;

    public ICommand ExportJsonCommand => _exportJson;

    public string MacroName
    {
        get => _macroName;
        set => SetProperty(ref _macroName, value);
    }

    public string SearchText
    {
        get => _searchText;
        set
        {
            if (SetProperty(ref _searchText, value))
            {
                RebuildLibrary();
            }
        }
    }

    public MacroSummary? SelectedLibraryMacro
    {
        get => _selectedLibraryMacro;
        set
        {
            if (SetProperty(ref _selectedLibraryMacro, value))
            {
                RefreshCommands();
            }
        }
    }

    public bool IsLocked
    {
        get => _isLocked;
        set
        {
            if (SetProperty(ref _isLocked, value))
            {
                OnPropertyChanged(nameof(IsInteractive));
                RefreshCommands();
            }
        }
    }

    public bool IsInteractive => !_isLocked;

    public void RebuildLibrary()
    {
        var previousId = _selectedLibraryMacro?.Id;
        LibraryMacros.Clear();
        foreach (var summary in _store.ListSummaries(_searchText))
        {
            LibraryMacros.Add(summary);
        }

        SelectedLibraryMacro = previousId.HasValue
            ? LibraryMacros.FirstOrDefault(m => m.Id == previousId.Value) ?? LibraryMacros.FirstOrDefault()
            : LibraryMacros.FirstOrDefault();
    }

    public void RefreshCommands()
    {
        _newMacro.RaiseCanExecuteChanged();
        _loadMacro.RaiseCanExecuteChanged();
        _saveMacro.RaiseCanExecuteChanged();
        _saveAsMacro.RaiseCanExecuteChanged();
        _renameMacro.RaiseCanExecuteChanged();
        _duplicateMacro.RaiseCanExecuteChanged();
        _deleteMacro.RaiseCanExecuteChanged();
        _importJson.RaiseCanExecuteChanged();
        _exportJson.RaiseCanExecuteChanged();
    }

    private void NewMacro()
    {
        if (_isLocked)
        {
            return;
        }

        if (_isTimelineDirty() && !_dialogs.Confirm(
                _localization.GetString("Macro.Library.ConfirmDiscardTitle"),
                _localization.GetString("Macro.Library.ConfirmDiscardBody")))
        {
            return;
        }

        var name = string.Format(CultureInfo.CurrentCulture, _localization.GetString("Macro.DefaultName"), _store.ListSummaries().Count + 1);
        _loadNewIntoTimeline(new MacroDocument { Name = name }, false);
        MacroName = name;
        _setMessage(string.Empty, false);
        _onChanged(null);
    }

    private void LoadSelected()
    {
        if (_isLocked || _selectedLibraryMacro is null)
        {
            return;
        }

        if (_isTimelineDirty() && !_dialogs.Confirm(
                _localization.GetString("Macro.Library.ConfirmDiscardTitle"),
                _localization.GetString("Macro.Library.ConfirmDiscardBody")))
        {
            return;
        }

        var loaded = _store.Load(_selectedLibraryMacro.Id);
        if (loaded is null)
        {
            return;
        }

        // Loading into the timeline never starts playback automatically.
        _loadIntoTimeline(loaded);
        MacroName = loaded.Document.Name;
        _setMessage(string.Format(CultureInfo.CurrentCulture, _localization.GetString("Macro.Library.Loaded"), loaded.Document.Name, loaded.Document.Actions.Count), false);
        _onChanged(null);
    }

    private void SaveMacro()
    {
        if (_isLocked)
        {
            return;
        }

        var sourceDoc = _getTimelineDocument() ?? _getLatestRecording();
        if (sourceDoc is null)
        {
            return;
        }

        var name = MacroName.Trim();
        if (name.Length == 0)
        {
            name = !string.IsNullOrWhiteSpace(sourceDoc.Name)
                ? sourceDoc.Name
                : string.Format(CultureInfo.CurrentCulture, _localization.GetString("Macro.DefaultName"), _store.ListSummaries().Count + 1);
        }

        var docToSave = new MacroDocument
        {
            Version = MacroDocument.CurrentVersion,
            Name = name,
            CreatedUtc = sourceDoc.CreatedUtc,
            Actions = sourceDoc.Actions.ToArray()
        };

        StoredMacro saved;
        if (_getTimelineMacroId() is { } existingId)
        {
            saved = _store.Save(new StoredMacro(existingId, docToSave, DateTimeOffset.UtcNow));
        }
        else
        {
            saved = _store.Create(docToSave);
            _clearLatestRecording();
        }

        _markTimelineSaved(saved);
        MacroName = saved.Document.Name;
        _setMessage(string.Format(CultureInfo.CurrentCulture, _localization.GetString("Macro.Saved"), saved.Document.Name), false);
        _onChanged(saved.Document);
    }

    private void SaveAsMacro()
    {
        var source = _getTimelineDocument();
        if (_isLocked || source is null)
        {
            return;
        }

        var name = MacroName.Trim();
        if (name.Length == 0)
        {
            name = string.Format(CultureInfo.CurrentCulture, _localization.GetString("Macro.DefaultName"), _store.ListSummaries().Count + 1);
        }

        var copy = new MacroDocument
        {
            Version = MacroDocument.CurrentVersion,
            Name = name,
            CreatedUtc = DateTimeOffset.UtcNow,
            Actions = source.Actions.ToArray()
        };

        var created = _store.Create(copy);
        _clearLatestRecording();
        _markTimelineSaved(created);
        MacroName = created.Document.Name;
        _setMessage(string.Format(CultureInfo.CurrentCulture, _localization.GetString("Macro.Saved"), created.Document.Name), false);
        _onChanged(created.Document);
    }

    private void RenameSelected()
    {
        if (_isLocked || _selectedLibraryMacro is null)
        {
            return;
        }

        var newName = MacroName.Trim();
        if (newName.Length == 0)
        {
            _setMessage(_localization.GetString("Macro.Library.Error.NameRequired"), true);
            return;
        }

        var renamed = _store.Rename(_selectedLibraryMacro.Id, newName);
        if (_getTimelineMacroId() == renamed.Id)
        {
            _syncTimelineRenamed(renamed.Document.Name);
        }

        _setMessage(string.Format(CultureInfo.CurrentCulture, _localization.GetString("Macro.Library.Renamed"), renamed.Document.Name), false);
        _onChanged(null);
    }

    private void DuplicateSelected()
    {
        if (_isLocked || _selectedLibraryMacro is null)
        {
            return;
        }

        var duplicated = _store.Duplicate(_selectedLibraryMacro.Id);
        _setMessage(string.Format(CultureInfo.CurrentCulture, _localization.GetString("Macro.Library.Duplicated"), duplicated.Document.Name), false);
        _onChanged(null);
    }

    private void DeleteSelected()
    {
        if (_isLocked || _selectedLibraryMacro is null)
        {
            return;
        }

        var target = _selectedLibraryMacro;
        if (!_dialogs.Confirm(
                _localization.GetString("Macro.Library.ConfirmDeleteTitle"),
                string.Format(CultureInfo.CurrentCulture, _localization.GetString("Macro.Library.ConfirmDeleteBody"), target.Name)))
        {
            return;
        }

        if (_store.Delete(target.Id))
        {
            if (_getTimelineMacroId() == target.Id)
            {
                _loadNewIntoTimeline(new MacroDocument { Name = string.Empty }, false);
            }

            _setMessage(string.Format(CultureInfo.CurrentCulture, _localization.GetString("Macro.Library.Deleted"), target.Name), false);
            _onChanged(null);
        }
    }

    private void ImportJson()
    {
        if (_isLocked)
        {
            return;
        }

        var path = _dialogs.PickOpenJsonFile();
        if (string.IsNullOrWhiteSpace(path))
        {
            return;
        }

        try
        {
            var json = File.ReadAllText(path);
            var imported = _transfer.ParseAndValidateImport(json);
            var baseName = string.IsNullOrWhiteSpace(imported.Name)
                ? Path.GetFileNameWithoutExtension(path)
                : imported.Name.Trim();

            var finalName = MakeUniqueImportName(baseName);
            var toStore = new MacroDocument
            {
                Version = MacroDocument.CurrentVersion,
                Name = finalName,
                CreatedUtc = imported.CreatedUtc,
                Actions = imported.Actions.ToArray()
            };

            // Imported macros always get a new stable ID, never overwrite existing macros, and never auto-play.
            var stored = _store.Create(toStore);
            _loadIntoTimeline(stored);
            MacroName = stored.Document.Name;
            _setMessage(string.Format(CultureInfo.CurrentCulture, _localization.GetString("Macro.Library.Imported"), stored.Document.Name, stored.Document.Actions.Count), false);
            _onChanged(null);
        }
        catch (Exception ex) when (ex is MacroFormatException or IOException or UnauthorizedAccessException)
        {
            _setMessage(string.Format(CultureInfo.CurrentCulture, _localization.GetString("Macro.Library.Error.ImportFailed"), ex.Message), true);
        }
    }

    private void ExportJson()
    {
        if (_isLocked)
        {
            return;
        }

        var doc = _getTimelineDocument()
            ?? (_selectedLibraryMacro is not null ? _store.Load(_selectedLibraryMacro.Id)?.Document : null);

        if (doc is null)
        {
            _setMessage(_localization.GetString("Macro.Error.NoMacro"), true);
            return;
        }

        var defaultName = string.IsNullOrWhiteSpace(doc.Name) ? "macro" : doc.Name;
        var path = _dialogs.PickSaveJsonFile(defaultName);
        if (string.IsNullOrWhiteSpace(path))
        {
            return;
        }

        try
        {
            var json = _transfer.ExportJson(doc);
            File.WriteAllText(path, json);
            _setMessage(string.Format(CultureInfo.CurrentCulture, _localization.GetString("Macro.Library.Exported"), defaultName), false);
        }
        catch (Exception ex) when (ex is MacroFormatException or IOException or UnauthorizedAccessException)
        {
            _setMessage(string.Format(CultureInfo.CurrentCulture, _localization.GetString("Macro.Library.Error.ExportFailed"), ex.Message), true);
        }
    }

    private string MakeUniqueImportName(string baseName)
    {
        if (!_store.ExistsByName(baseName))
        {
            return baseName;
        }

        var candidate = $"{baseName} (Imported)";
        var index = 2;
        while (_store.ExistsByName(candidate))
        {
            candidate = $"{baseName} (Imported {index++})";
        }

        return candidate;
    }
}
