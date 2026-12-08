using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows.Data;
using PiSmtLite.App.Infrastructure;
using PiSmtLite.App.Services;
using PiSmtLite.Core.Models;
using PiSmtLite.Core.Services;

namespace PiSmtLite.App.ViewModels;

public sealed class SecurityViewModel : ObservableObject
{
    private readonly IDialogService _dialogs;
    private readonly Func<IPiSession?> _session;
    private readonly SafetyContext _safety;
    private readonly Action<string> _setStatus;

    private bool _isBusy;
    private string _busyText = "";
    private string _statusText = "";
    private string _identityFilter = "";
    private string _mappingFilter = "";
    private PiIdentityInfo? _selectedIdentity;
    private PiMappingInfo? _selectedMapping;
    private string? _selectedMember;
    private string? _memberToAdd;
    private string _newIdentityName = "";
    private string _selectedNewIdentityType = "PIIdentity";
    private string _newMappingName = "";
    private string _newMappingPrincipal = "";
    private string _newMappingIdentity = "";
    private string _selectedMappingType = "Windows";

    public SecurityViewModel(IDialogService dialogs, Func<IPiSession?> sessionProvider, SafetyContext safety, Action<string> setStatus)
    {
        _dialogs = dialogs;
        _session = sessionProvider;
        _safety = safety;
        _setStatus = setStatus;

        _safety.Guard.Changed += (_, _) =>
        {
            OnPropertyChanged(nameof(IsWriteEnabled));
            RaiseCommandStates();
        };

        IdentityView = CollectionViewSource.GetDefaultView(Identities);
        IdentityView.Filter = FilterIdentity;
        MappingView = CollectionViewSource.GetDefaultView(Mappings);
        MappingView.Filter = FilterMapping;

        RefreshCommand = new AsyncRelayCommand(LoadAsync, () => !IsBusy, ShowError);
        CreateIdentityCommand = new AsyncRelayCommand(CreateIdentityAsync,
            () => IsWriteEnabled && !IsBusy && !string.IsNullOrWhiteSpace(NewIdentityName), ShowError);
        DeleteIdentityCommand = new AsyncRelayCommand(DeleteIdentityAsync, () => IsWriteEnabled && !IsBusy && SelectedIdentity is not null, ShowError);
        ToggleIdentityCommand = new AsyncRelayCommand(ToggleIdentityAsync, () => IsWriteEnabled && !IsBusy && SelectedIdentity is not null, ShowError);
        AddMemberCommand = new AsyncRelayCommand(AddMemberAsync,
            () => IsWriteEnabled && !IsBusy && SelectedIdentity is not null && !string.IsNullOrWhiteSpace(MemberToAdd), ShowError);
        RemoveMemberCommand = new AsyncRelayCommand(RemoveMemberAsync,
            () => IsWriteEnabled && !IsBusy && SelectedIdentity is not null && !string.IsNullOrWhiteSpace(SelectedMember), ShowError);
        CreateMappingCommand = new AsyncRelayCommand(CreateMappingAsync,
            () => IsWriteEnabled && !IsBusy && !string.IsNullOrWhiteSpace(NewMappingName) &&
                  !string.IsNullOrWhiteSpace(NewMappingPrincipal) && !string.IsNullOrWhiteSpace(NewMappingIdentity), ShowError);
        DeleteMappingCommand = new AsyncRelayCommand(DeleteMappingAsync, () => IsWriteEnabled && !IsBusy && SelectedMapping is not null, ShowError);
        ToggleMappingCommand = new AsyncRelayCommand(ToggleMappingAsync, () => IsWriteEnabled && !IsBusy && SelectedMapping is not null, ShowError);
    }

    public ObservableCollection<PiIdentityInfo> Identities { get; } = new();
    public ObservableCollection<PiMappingInfo> Mappings { get; } = new();
    public ObservableCollection<PiDatabaseSecurityInfo> DatabaseSecurity { get; } = new();
    public ObservableCollection<string> Members { get; } = new();
    public ObservableCollection<string> AddableMembers { get; } = new();
    public ObservableCollection<string> IdentityTypes { get; } = new() { "PIIdentity", "PIUser", "PIGroup" };
    public ObservableCollection<string> MappingTypes { get; } = new() { "Windows", "Role", "ClientCredential", "OIDC" };

    public ICollectionView IdentityView { get; }
    public ICollectionView MappingView { get; }

    public AsyncRelayCommand RefreshCommand { get; }
    public AsyncRelayCommand CreateIdentityCommand { get; }
    public AsyncRelayCommand DeleteIdentityCommand { get; }
    public AsyncRelayCommand ToggleIdentityCommand { get; }
    public AsyncRelayCommand AddMemberCommand { get; }
    public AsyncRelayCommand RemoveMemberCommand { get; }
    public AsyncRelayCommand CreateMappingCommand { get; }
    public AsyncRelayCommand DeleteMappingCommand { get; }
    public AsyncRelayCommand ToggleMappingCommand { get; }

    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (SetProperty(ref _isBusy, value))
            {
                RaiseCommandStates();
            }
        }
    }

    public string BusyText
    {
        get => _busyText;
        private set => SetProperty(ref _busyText, value);
    }

    public string StatusText
    {
        get => _statusText;
        private set => SetProperty(ref _statusText, value);
    }

    public string IdentityFilter
    {
        get => _identityFilter;
        set
        {
            if (SetProperty(ref _identityFilter, value))
            {
                IdentityView.Refresh();
            }
        }
    }

    public string MappingFilter
    {
        get => _mappingFilter;
        set
        {
            if (SetProperty(ref _mappingFilter, value))
            {
                MappingView.Refresh();
            }
        }
    }

    public PiIdentityInfo? SelectedIdentity
    {
        get => _selectedIdentity;
        set
        {
            if (SetProperty(ref _selectedIdentity, value))
            {
                OnPropertyChanged(nameof(HasIdentity));
                OnPropertyChanged(nameof(IdentityTitle));
                OnPropertyChanged(nameof(IdentityEnabledText));
                UpdateMembers();
                RaiseCommandStates();
            }
        }
    }

    public PiMappingInfo? SelectedMapping
    {
        get => _selectedMapping;
        set
        {
            if (SetProperty(ref _selectedMapping, value))
            {
                OnPropertyChanged(nameof(HasMapping));
                RaiseCommandStates();
            }
        }
    }

    public string? SelectedMember
    {
        get => _selectedMember;
        set => SetProperty(ref _selectedMember, value);
    }

    public string? MemberToAdd
    {
        get => _memberToAdd;
        set => SetProperty(ref _memberToAdd, value);
    }

    public string NewIdentityName
    {
        get => _newIdentityName;
        set => SetProperty(ref _newIdentityName, value);
    }

    public string SelectedNewIdentityType
    {
        get => _selectedNewIdentityType;
        set => SetProperty(ref _selectedNewIdentityType, value);
    }

    public string NewMappingName
    {
        get => _newMappingName;
        set => SetProperty(ref _newMappingName, value);
    }

    public string NewMappingPrincipal
    {
        get => _newMappingPrincipal;
        set => SetProperty(ref _newMappingPrincipal, value);
    }

    public string NewMappingIdentity
    {
        get => _newMappingIdentity;
        set => SetProperty(ref _newMappingIdentity, value);
    }

    public string SelectedMappingType
    {
        get => _selectedMappingType;
        set => SetProperty(ref _selectedMappingType, value);
    }

    public bool HasIdentity => SelectedIdentity is not null;
    public bool HasMapping => SelectedMapping is not null;
    public bool IsWriteEnabled => _safety.Guard.IsEnabled;
    public string IdentityTitle => SelectedIdentity?.Name ?? "Идентичность не выбрана";
    public string IdentityEnabledText => SelectedIdentity is null ? "" : SelectedIdentity.Enabled ? "Включена" : "Отключена";

    public async Task InitializeAsync(IPiSession session)
    {
        Clear();
        await LoadAsync().ConfigureAwait(true);
    }

    private void Clear()
    {
        Identities.Clear();
        Mappings.Clear();
        DatabaseSecurity.Clear();
        Members.Clear();
        AddableMembers.Clear();
        SelectedIdentity = null;
        SelectedMapping = null;
        StatusText = "";
    }

    private async Task LoadAsync()
    {
        var session = _session();
        if (session is null)
        {
            return;
        }

        IsBusy = true;
        BusyText = "Чтение безопасности…";
        var selectedIdentityName = SelectedIdentity?.Name;
        var selectedMappingName = SelectedMapping?.Name;

        try
        {
            var snapshot = await session.LoadSecurityAsync().ConfigureAwait(true);
            Identities.Clear();
            foreach (var identity in snapshot.Identities)
            {
                Identities.Add(identity);
            }

            Mappings.Clear();
            foreach (var mapping in snapshot.Mappings)
            {
                Mappings.Add(mapping);
            }

            DatabaseSecurity.Clear();
            foreach (var security in snapshot.DatabaseSecurity)
            {
                DatabaseSecurity.Add(security);
            }

            AddableMembers.Clear();
            foreach (var name in Identities.Select(i => i.Name).OrderBy(n => n, StringComparer.OrdinalIgnoreCase))
            {
                AddableMembers.Add(name);
            }

            IdentityView.Refresh();
            MappingView.Refresh();

            SelectedIdentity = Identities.FirstOrDefault(i => string.Equals(i.Name, selectedIdentityName, StringComparison.OrdinalIgnoreCase))
                               ?? Identities.FirstOrDefault();
            SelectedMapping = Mappings.FirstOrDefault(m => string.Equals(m.Name, selectedMappingName, StringComparison.OrdinalIgnoreCase))
                              ?? Mappings.FirstOrDefault();

            StatusText = $"Идентичностей: {Identities.Count} · маппингов: {Mappings.Count} · правил БД: {DatabaseSecurity.Count}";
            _setStatus($"Безопасность: {StatusText}");
        }
        finally
        {
            IsBusy = false;
            BusyText = "";
        }
    }

    private void UpdateMembers()
    {
        Members.Clear();
        foreach (var member in SelectedIdentity?.Members ?? Array.Empty<string>())
        {
            Members.Add(member);
        }

        SelectedMember = null;
    }

    private async Task CreateIdentityAsync()
    {
        var session = _session();
        if (session is null)
        {
            return;
        }

        IsBusy = true;
        try
        {
            await session.CreateIdentityAsync(NewIdentityName.Trim(), SelectedNewIdentityType).ConfigureAwait(true);
            _safety.Audit.Log("identity.create", NewIdentityName.Trim(), $"type={SelectedNewIdentityType}");
            _setStatus($"Создана идентичность {NewIdentityName}");
            NewIdentityName = "";
            await LoadAsync().ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            _dialogs.ShowError("Не удалось создать идентичность", ex.Message);
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task DeleteIdentityAsync()
    {
        var session = _session();
        if (session is null || SelectedIdentity is null)
        {
            return;
        }

        if (!_dialogs.Confirm("Удаление идентичности",
                $"Удалить идентичность «{SelectedIdentity.Name}»? Действие необратимо."))
        {
            return;
        }

        if (!_dialogs.Confirm("Последнее подтверждение",
                $"Ещё раз: удалить «{SelectedIdentity.Name}» из PI Data Archive?\n" +
                "Восстановить её можно будет только вручную. Продолжить?"))
        {
            return;
        }

        IsBusy = true;
        try
        {
            await session.DeleteIdentityAsync(SelectedIdentity.Name).ConfigureAwait(true);
            _safety.Audit.Log("identity.delete", SelectedIdentity.Name);
            _setStatus($"Удалена идентичность {SelectedIdentity.Name}");
            await LoadAsync().ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            _dialogs.ShowError("Не удалось удалить", ex.Message);
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task ToggleIdentityAsync()
    {
        var session = _session();
        if (session is null || SelectedIdentity is null)
        {
            return;
        }

        IsBusy = true;
        try
        {
            await session.SetIdentityEnabledAsync(SelectedIdentity.Name, !SelectedIdentity.Enabled).ConfigureAwait(true);
            _safety.Audit.Log("identity.setEnabled", SelectedIdentity.Name, $"enabled={!SelectedIdentity.Enabled}");
            _setStatus($"Идентичность {SelectedIdentity.Name}: {(!SelectedIdentity.Enabled ? "включена" : "отключена")}");
            await LoadAsync().ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            _dialogs.ShowError("Не удалось изменить идентичность", ex.Message);
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task AddMemberAsync()
    {
        var session = _session();
        if (session is null || SelectedIdentity is null || string.IsNullOrWhiteSpace(MemberToAdd))
        {
            return;
        }

        IsBusy = true;
        try
        {
            await session.AddIdentityMemberAsync(SelectedIdentity.Name, MemberToAdd).ConfigureAwait(true);
            _safety.Audit.Log("identity.addMember", SelectedIdentity.Name, $"member={MemberToAdd}");
            _setStatus($"{MemberToAdd} добавлен в {SelectedIdentity.Name}");
            await LoadAsync().ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            _dialogs.ShowError("Не удалось добавить членство", ex.Message);
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task RemoveMemberAsync()
    {
        var session = _session();
        if (session is null || SelectedIdentity is null || string.IsNullOrWhiteSpace(SelectedMember))
        {
            return;
        }

        IsBusy = true;
        try
        {
            await session.RemoveIdentityMemberAsync(SelectedIdentity.Name, SelectedMember).ConfigureAwait(true);
            _safety.Audit.Log("identity.removeMember", SelectedIdentity.Name, $"member={SelectedMember}");
            _setStatus($"{SelectedMember} убран из {SelectedIdentity.Name}");
            await LoadAsync().ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            _dialogs.ShowError("Не удалось убрать членство", ex.Message);
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task CreateMappingAsync()
    {
        var session = _session();
        if (session is null)
        {
            return;
        }

        IsBusy = true;
        try
        {
            await session.CreateMappingAsync(NewMappingName.Trim(), NewMappingPrincipal.Trim(), NewMappingIdentity.Trim(), SelectedMappingType).ConfigureAwait(true);
            _safety.Audit.Log("mapping.create", NewMappingName.Trim(),
                $"principal={NewMappingPrincipal}; identity={NewMappingIdentity}; type={SelectedMappingType}");
            _setStatus($"Создан mapping {NewMappingName}");
            NewMappingName = "";
            NewMappingPrincipal = "";
            NewMappingIdentity = "";
            await LoadAsync().ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            _dialogs.ShowError("Не удалось создать mapping", ex.Message);
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task DeleteMappingAsync()
    {
        var session = _session();
        if (session is null || SelectedMapping is null)
        {
            return;
        }

        if (!_dialogs.Confirm("Удаление mapping", $"Удалить mapping «{SelectedMapping.Name}»?"))
        {
            return;
        }

        if (!_dialogs.Confirm("Последнее подтверждение",
                $"Ещё раз: удалить mapping «{SelectedMapping.Name}»?\nВосстановить его можно будет только вручную. Продолжить?"))
        {
            return;
        }

        IsBusy = true;
        try
        {
            await session.DeleteMappingAsync(SelectedMapping.Name).ConfigureAwait(true);
            _safety.Audit.Log("mapping.delete", SelectedMapping.Name);
            _setStatus($"Удалён mapping {SelectedMapping.Name}");
            await LoadAsync().ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            _dialogs.ShowError("Не удалось удалить mapping", ex.Message);
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task ToggleMappingAsync()
    {
        var session = _session();
        if (session is null || SelectedMapping is null)
        {
            return;
        }

        IsBusy = true;
        try
        {
            await session.SetMappingEnabledAsync(SelectedMapping.Name, !SelectedMapping.Enabled).ConfigureAwait(true);
            _safety.Audit.Log("mapping.setEnabled", SelectedMapping.Name, $"enabled={!SelectedMapping.Enabled}");
            _setStatus($"Mapping {SelectedMapping.Name} {(SelectedMapping.Enabled ? "отключён" : "включён")}");
            await LoadAsync().ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            _dialogs.ShowError("Не удалось изменить mapping", ex.Message);
        }
        finally
        {
            IsBusy = false;
        }
    }

    private bool FilterIdentity(object item)
    {
        if (string.IsNullOrWhiteSpace(IdentityFilter) || item is not PiIdentityInfo identity)
        {
            return true;
        }

        return identity.Name.Contains(IdentityFilter, StringComparison.OrdinalIgnoreCase) ||
               identity.Description.Contains(IdentityFilter, StringComparison.OrdinalIgnoreCase) ||
               identity.Members.Any(m => m.Contains(IdentityFilter, StringComparison.OrdinalIgnoreCase));
    }

    private bool FilterMapping(object item)
    {
        if (string.IsNullOrWhiteSpace(MappingFilter) || item is not PiMappingInfo mapping)
        {
            return true;
        }

        return mapping.Name.Contains(MappingFilter, StringComparison.OrdinalIgnoreCase) ||
               mapping.Principal.Contains(MappingFilter, StringComparison.OrdinalIgnoreCase) ||
               mapping.Identity.Contains(MappingFilter, StringComparison.OrdinalIgnoreCase);
    }

    private void ShowError(Exception ex)
    {
        _dialogs.ShowError("Ошибка безопасности", ex.Message);
    }

    private void RaiseCommandStates()
    {
        RefreshCommand.RaiseCanExecuteChanged();
        CreateIdentityCommand.RaiseCanExecuteChanged();
        DeleteIdentityCommand.RaiseCanExecuteChanged();
        ToggleIdentityCommand.RaiseCanExecuteChanged();
        AddMemberCommand.RaiseCanExecuteChanged();
        RemoveMemberCommand.RaiseCanExecuteChanged();
        CreateMappingCommand.RaiseCanExecuteChanged();
        DeleteMappingCommand.RaiseCanExecuteChanged();
        ToggleMappingCommand.RaiseCanExecuteChanged();
    }
}
