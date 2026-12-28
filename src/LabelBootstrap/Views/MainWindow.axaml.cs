using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Net;
using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using LabelBootstrap.Models;
using LabelBootstrap.Services;
using LabelBootstrap.ViewModels;
using Okisioli.Teacups.Connect.GitHub;
using Okisioli.Teacups.UI.Core;
using Okisioli.Teacups.UI.Core.Avalonia;

namespace LabelBootstrap.Views;

public partial class MainWindow : Window
{
    private readonly GitHubCliAuthentication authentication;
    private readonly GitHubRepositoryService repositories;
    private readonly GitHubConnectionPreference connectionPreference;
    private readonly IDialogService dialogs;
    private readonly CancellationTokenSource lifetime = new();
    private readonly ObservableCollection<LabelRow> labels = [];
    private readonly List<LabelRow> presetRows = [];

    private GitHubRepository? profileRepository;
    private GitHubRepository? selectedRepository;
    private List<LabelPresetEntry> savedLabels = [];
    private GitHubRepository[] repositoryChoices = [];
    private CancellationTokenSource? signInCancellation;
    private string? githubToken;
    private string? loadedAccount;
    private bool connectedWithToken;
    private bool cliAvailable;
    private bool ready;
    private TextBox? cellEditor;
    private LabelRow? newLabel;
    private Flyout? colorFlyout;
    private bool cancelColorEdit;
    private bool busy;
    private bool confirmingRepositorySelection;
    private LabelPlan? pendingApplyPlan;

    public MainWindow() : this(new GitHubCliAuthentication(), new GitHubRepositoryService(),
        new GitHubConnectionPreference()) { }

    internal MainWindow(GitHubCliAuthentication authentication, GitHubRepositoryService repositories,
        GitHubConnectionPreference connectionPreference)
    {
        this.authentication = authentication;
        this.repositories = repositories;
        this.connectionPreference = connectionPreference;
        InitializeComponent();
        GitHubTokenBox.TextChanged += (_, _) => UpdateTokenButton();
        dialogs = new DialogService(DialogHost.DialogNavigationPage, DialogHost.DialogSheet,
            DialogPresentation.Platform);
        ConfigureBackdrop();
        PresetGrid.ItemsSource = labels;
        PresetGrid.AddHandler(KeyDownEvent, LabelGridKeyDown, RoutingStrategies.Tunnel);
        RepositoryPicker.AddHandler(KeyDownEvent, RepositoryPickerKeyDown, RoutingStrategies.Tunnel);
        Opened += OnOpened;
        Closed += (_, _) => lifetime.Cancel();
        UpdateControls();
    }

    private async void OnOpened(object? sender, EventArgs e)
    {
        Opened -= OnOpened;
        cliAvailable = IsGitHubCliOnPath();
        ready = true;
        UpdateControls();

        if (connectionPreference.IsSignedOut)
            ConnectionText.Text = "Signed out of Label Bootstrap.";
        else if (cliAvailable && !lifetime.IsCancellationRequested)
            await ConnectAsync();
    }

    private static bool IsGitHubCliOnPath()
    {
        var executable = OperatingSystem.IsWindows() ? "gh.exe" : "gh";
        var path = Environment.GetEnvironmentVariable("PATH") ?? "";
        foreach (var directory in path.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            if (File.Exists(Path.Combine(directory.Trim('"'), executable)))
                return true;
        }

        return false;
    }

    private void UpdateTokenButton() =>
        ConnectTokenButton.IsEnabled = ready && !busy && !string.IsNullOrWhiteSpace(GitHubTokenBox.Text);

    private async void ConnectTokenClicked(object? sender, RoutedEventArgs e)
    {
        if (busy || GitHubTokenBox.Text?.Trim() is not { Length: > 0 } token)
            return;

        GitHubTokenBox.Text = "";
        await ConnectAsync(suppliedToken: token);
    }

    private async void ConnectCliClicked(object? sender, RoutedEventArgs e) =>
        await ConnectAsync(allowBrowserSignIn: true);

    private async void RefreshGitHubClicked(object? sender, RoutedEventArgs e) =>
        await ConnectAsync(allowBrowserSignIn: !connectedWithToken, suppliedToken: connectedWithToken ? githubToken : null);

    private async Task ConnectAsync(bool allowBrowserSignIn = false, string? suppliedToken = null)
    {
        SetBusy(true);
        SignInPanel.IsVisible = false;
        ConnectionError.IsVisible = false;
        ConnectionText.Text = suppliedToken is null ? "Checking GitHub CLI…" : "Checking GitHub token…";
        using var connection = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        connection.CancelAfter(TimeSpan.FromMinutes(15));
        try
        {
            var account = suppliedToken is null
                ? await authentication.GetLoginAsync(connection.Token)
                : await repositories.GetLoginAsync(suppliedToken, connection.Token);
            if (account is null && allowBrowserSignIn)
            {
                signInCancellation = connection;
                ConnectionText.Text = "Starting GitHub sign-in…";
                var code = new Progress<string>(value => ShowDeviceCode(value, connection));
                await authentication.SignInAsync(code, connection.Token);
                account = await authentication.GetLoginAsync(connection.Token);
            }

            if (account is null)
            {
                ClearConnection();
                ConnectionText.Text = "";
                return;
            }

            ConnectionText.Text = $"Signed in as @{account}. Loading GitHub labels and repositories…";
            var token = suppliedToken ?? await authentication.GetAccessTokenAsync(connection.Token);
            var choices = await repositories.ListWritableRepositoriesAsync(token, connection.Token);
            if (allowBrowserSignIn)
                connectionPreference.ResumeSignIn();

            var profileName = $"{account}/{account}";
            var profile = choices.FirstOrDefault(repo => SameRepository(repo.FullName, profileName));
            List<LabelPresetEntry>? loadedLabels = null;
            if (profile is not null)
            {
                try
                {
                    loadedLabels = await repositories.ListLabelsAsync(profile, token, connection.Token);
                }
                catch (HttpRequestException error) when (error.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.NotFound)
                {
                    profile = null;
                }
            }

            if (!SameRepository(loadedAccount, account) || loadedLabels is null
                || !savedLabels.ToHashSet().SetEquals(loadedLabels))
                ReplaceDefaults(loadedLabels ?? []);
            loadedAccount = account;
            githubToken = token;
            connectedWithToken = suppliedToken is not null;
            GitHubTokenBox.Text = "";
            profileRepository = profile;
            ResultText.Text = "";
            repositoryChoices = choices.Where(repo => !SameRepository(repo.FullName, profileName)).ToArray();
            ClearRepositorySelection();
            RepositoryPicker.ItemsSource = repositoryChoices;
            AccountText.Text = $"Connected as @{account}";
            ConnectionText.Text = "";
            if (profile is null)
                ReportConnectionError($"A writable GitHub profile repository ({profileName}) is required. Refresh GitHub after it becomes available.");
        }
        catch (GitHubCliException error)
        {
            ClearConnection();
            ConnectionText.Text = "";
            if (error.IsMissing)
            {
                cliAvailable = false;
                UpdateControls();
            }
            else
                ReportConnectionError(error.Message);
        }
        catch (HttpRequestException error)
        {
            ClearConnection();
            ConnectionText.Text = "";
            ReportConnectionError(suppliedToken is not null && error.StatusCode == HttpStatusCode.Unauthorized
                ? "GitHub rejected the token. Check that it is valid and try again."
                : GitHubRepositoryService.DescribeFailure(error));
        }
        catch (JsonException)
        {
            ClearConnection();
            ConnectionText.Text = "";
            ReportConnectionError("GitHub returned unreadable account, repository, or label data.");
        }
        catch (InvalidDataException error)
        {
            ClearConnection();
            ConnectionText.Text = "";
            ReportConnectionError(error.Message);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            ClearConnection();
            ConnectionText.Text = "";
            ReportConnectionError("Could not save your GitHub connection preference.");
        }
        catch (OperationCanceledException) when (!lifetime.IsCancellationRequested)
        {
            ConnectionText.Text = loadedAccount is not null ? "" : "Sign-in stopped.";
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested)
        {
        }
        finally
        {
            signInCancellation = null;
            SignInPanel.IsVisible = false;
            DeviceCodeText.Text = "";
            SetBusy(false);
            await RefreshRepositoryPreviewAsync(force: true);
        }
    }

    private void ShowDeviceCode(string code, CancellationTokenSource connection)
    {
        if (signInCancellation != connection || connection.IsCancellationRequested)
            return;

        ConnectionText.Text = "Enter this one-time code on GitHub in your browser.";
        DeviceCodeText.Text = code;
        SignInPanel.IsVisible = true;
        OpenGitHub();
    }

    private void OpenGitHubClicked(object? sender, RoutedEventArgs e) => OpenGitHub();

    private void OpenGitHub()
    {
        try
        {
            using var browser = Process.Start(new ProcessStartInfo(GitHubCliAuthentication.DeviceVerificationUrl.AbsoluteUri)
            {
                UseShellExecute = true
            });
        }
        catch (Exception error) when (error is Win32Exception or InvalidOperationException)
        {
            ReportConnectionError("Open github.com/login/device in your browser and enter the code shown above.");
        }
    }

    private void CancelSignInClicked(object? sender, RoutedEventArgs e) => signInCancellation?.Cancel();

    private async void SignOutClicked(object? sender, RoutedEventArgs e)
    {
        if (loadedAccount is null || busy)
            return;

        ClearConnection();
        ConnectionText.Text = "Signed out of Label Bootstrap.";
        ConnectionError.IsVisible = false;
        ResultText.Text = "";
        try
        {
            connectionPreference.RememberSignOut();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            ReportConnectionError("Could not remember sign-out for the next launch.");
        }

        await RefreshRepositoryPreviewAsync(force: true);
    }

    private GitHubRepository? SelectedRepository => selectedRepository;

    private static bool SameRepository(string? first, string? second) =>
        string.Equals(first, second, StringComparison.OrdinalIgnoreCase);

    private async void RepositoryPickerKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || e.KeyModifiers != KeyModifiers.None || busy)
            return;

        var search = RepositoryPicker.Text?.Trim();
        if (search is not { Length: > 0 })
            return;

        var match = repositoryChoices.FirstOrDefault(repo => SameRepository(repo.FullName, search));
        if (match is null)
            return;

        e.Handled = true;
        await SelectRepositoryAsync(match);
    }

    private async void ClearRepositoryClicked(object? sender, RoutedEventArgs e)
    {
        ClearRepositorySelection();
        await RefreshRepositoryPreviewAsync();
        RepositoryPicker.Focus();
    }

    private void ClearRepositorySelection()
    {
        selectedRepository = null;
        RepositoryPicker.IsDropDownOpen = false;
        RepositoryPicker.SelectedItem = null;
        RepositoryPicker.Text = "";
    }

    private void RepositoryChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (RepositoryPicker.SelectedItem is not GitHubRepository repository)
            return;

        // Let AutoCompleteBox finish committing its text and closing the dropdown first.
        Dispatcher.UIThread.Post(async () =>
        {
            if (ReferenceEquals(RepositoryPicker.SelectedItem, repository)
                && SameRepository(RepositoryPicker.Text, repository.FullName))
                await SelectRepositoryAsync(repository);
        });
    }

    private async Task SelectRepositoryAsync(GitHubRepository repository)
    {
        if (!ready || busy || confirmingRepositorySelection || profileRepository is null || SelectedRepository is not null)
            return;

        RepositoryPicker.IsDropDownOpen = false;
        colorFlyout?.Hide();
        if (!PresetGrid.CommitEdit() || (HasDefaultEdits && !await ResolveDefaultEditsAsync()))
        {
            if (!lifetime.IsCancellationRequested)
            {
                ClearRepositorySelection();
                PresetGrid.Focus();
            }
            return;
        }

        if (lifetime.IsCancellationRequested)
            return;

        selectedRepository = repository;
        ResultText.Text = "";
        var refresh = RefreshRepositoryPreviewAsync();
        ClearRepositoryButton.Focus();
        await refresh;
    }

    private async Task<bool> ResolveDefaultEditsAsync()
    {
        confirmingRepositorySelection = true;
        try
        {
            var answer = await dialogs.ShowDialogAsync("Unsaved default labels", dialog => dialog
                .Message("You have unsaved changes to your default labels. Apply or discard them before opening the repository comparison, or go back to keep editing.")
                .Confirm("Apply")
                .Alternative("Discard")
                .Cancel("Back"));

            if (lifetime.IsCancellationRequested)
                return false;

            switch (answer.Choice)
            {
                case DialogChoice.Confirm:
                    return await ApplyDefaultChangesAsync();
                case DialogChoice.Alternative:
                    DiscardDefaultChanges();
                    return true;
                default:
                    return false;
            }
        }
        finally
        {
            confirmingRepositorySelection = false;
        }
    }

    private void ClearConnection()
    {
        loadedAccount = null;
        githubToken = null;
        connectedWithToken = false;
        GitHubTokenBox.Text = "";
        profileRepository = null;
        repositoryChoices = [];
        ReplaceDefaults([]);
        RepositoryPicker.ItemsSource = null;
        ClearRepositorySelection();
        UpdateControls();
    }

    private void ReportConnectionError(string message)
    {
        ConnectionError.Text = message;
        ConnectionError.IsVisible = true;
    }

    private void LabelCellBeginningEdit(object? sender, DataGridBeginningEditEventArgs e)
    {
        // The grid normally starts editing on any click in its current cell.
        if (e.Row.DataContext is not LabelRow { CanEdit: true }
            || e.EditingEventArgs is PointerPressedEventArgs { ClickCount: < 2 })
            e.Cancel = true;
    }

    private void LabelCellPreparingForEdit(object? sender, DataGridPreparingCellForEditEventArgs e)
    {
        cellEditor = e.EditingElement as TextBox;
        if (cellEditor is { } editor)
        {
            editor.SelectAll();
            editor.TextChanged += LabelEditorTextChanged;
        }
        UpdateControls();
    }

    private void LabelEditorTextChanged(object? sender, TextChangedEventArgs e) => UpdateControls();

    private void LabelGridKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.KeyModifiers != KeyModifiers.None)
            return;

        if (e.Key == Key.Enter && ReferenceEquals(e.Source, cellEditor))
        {
            e.Handled = true;
            PresetGrid.CommitEdit();
        }
        else if (e.Key == Key.Escape && ReferenceEquals(e.Source, cellEditor))
        {
            e.Handled = true;
            var draft = cellEditor?.DataContext as LabelRow;
            if (PresetGrid.CancelEdit())
            {
                ResultText.Text = "";
                if (draft is not null && draft == newLabel)
                    DiscardNewLabel();
            }
        }
        else if (e.Key == Key.Enter && cellEditor is null && e.Source is DataGrid
                 && PresetGrid.CurrentColumn is { IsReadOnly: false })
        {
            e.Handled = PresetGrid.BeginEdit(e);
        }
    }

    private void LabelCellEditEnding(object? sender, DataGridCellEditEndingEventArgs e)
    {
        if (e.EditAction != DataGridEditAction.Commit || e.Row.DataContext is not LabelRow { CanEdit: true } label
            || e.EditingElement is not TextBox textBox)
            return;

        UpdateLabel(label, EditedLabel(label, textBox, e.Column));
    }

    private LabelPresetEntry EditedLabel(LabelRow label, TextBox editor, DataGridColumn? column)
    {
        var text = editor.Text?.Trim() ?? "";
        return column == PresetGrid.Columns[1]
            ? label.Entry with { Name = text == label.Name ? text : LabelName.Format(text) }
            : label.Entry with { Description = text };
    }

    private void LabelCellEditEnded(object? sender, DataGridCellEditEndedEventArgs e)
    {
        if (cellEditor is { } editor)
            editor.TextChanged -= LabelEditorTextChanged;
        cellEditor = null;
        UpdateControls();
        Dispatcher.UIThread.Post(RefreshLabelGrid);
    }

    private void AddLabelClicked(object? sender, RoutedEventArgs e)
    {
        if (!PresetGrid.CommitEdit())
            return;

        if (newLabel is null)
        {
            newLabel = new LabelRow(new LabelPresetEntry("", "808080", ""));
            presetRows.Add(newLabel);
            RefreshLabelGrid();
        }

        var nameColumn = PresetGrid.Columns[1];
        PresetGrid.SelectedItem = newLabel;
        PresetGrid.CurrentColumn = nameColumn;
        PresetGrid.ScrollIntoView(newLabel, nameColumn);
        PresetGrid.Focus();
        PresetGrid.BeginEdit();
        UpdateControls();
    }

    private void RemoveLabelClicked(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: LabelRow { CanEdit: true } label })
            return;

        if (label == newLabel)
        {
            PresetGrid.CancelEdit();
            DiscardNewLabel();
        }
        else if (PresetGrid.CommitEdit())
        {
            presetRows.Remove(label);
            RefreshLabelGrid();
        }
    }

    private void DiscardNewLabel()
    {
        if (newLabel is not { } draft)
            return;

        newLabel = null;
        presetRows.Remove(draft);
        RefreshLabelGrid();
    }

    private void LabelColorClicked(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: LabelRow { CanEdit: true } label } button
            || FlyoutBase.GetAttachedFlyout(button) is not Flyout { Content: ColorView view } flyout
            || !PresetGrid.CommitEdit())
            return;

        view.DataContext = label;
        view.Color = label.Color;
        flyout.ShowAt(button);
    }

    private void LabelColorClosed(object? sender, EventArgs e)
    {
        if (sender is not Flyout { Content: ColorView view })
            return;

        if (!cancelColorEdit && view.DataContext is LabelRow { CanEdit: true } label
            && view.Color != label.Color)
        {
            var color = view.Color;
            UpdateLabel(label, label.Entry with { Color = $"{color.R:x2}{color.G:x2}{color.B:x2}" });
        }

        view.RemoveHandler(KeyDownEvent, LabelColorKeyDown);
        view.DataContext = null;
        colorFlyout = null;
        Dispatcher.UIThread.Post(RefreshLabelGrid);
    }

    private void LabelColorOpened(object? sender, EventArgs e)
    {
        if (sender is not Flyout { Content: ColorView view } flyout)
            return;

        colorFlyout = flyout;
        cancelColorEdit = false;
        view.AddHandler(KeyDownEvent, LabelColorKeyDown, RoutingStrategies.Bubble, handledEventsToo: true);
        view.Focus();
    }

    private void LabelColorKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.KeyModifiers != KeyModifiers.None || e.Key is not (Key.Enter or Key.Escape))
            return;

        e.Handled = true;
        cancelColorEdit = e.Key == Key.Escape;
        colorFlyout?.Hide();
    }

    private void UpdateLabel(LabelRow label, LabelPresetEntry entry)
    {
        if (entry == label.Entry)
            return;

        label.Update(entry);
        if (label == newLabel && !label.IsNew)
            newLabel = null;
        ResultText.Text = "";
        UpdateControls();
    }

    private async void CancelClicked(object? sender, RoutedEventArgs e)
    {
        ResultText.Text = "";
        if (SelectedRepository is not null)
        {
            ClearRepositorySelection();
            await RefreshRepositoryPreviewAsync();
            RepositoryPicker.Focus();
            return;
        }

        DiscardDefaultChanges();
    }

    private void DiscardDefaultChanges()
    {
        PresetGrid.CancelEdit();
        ReplaceDefaults(savedLabels);
        RefreshLabelGrid();
    }

    private void ReplaceDefaults(List<LabelPresetEntry> defaults)
    {
        savedLabels = defaults;
        newLabel = null;
        presetRows.Clear();
        foreach (var label in defaults)
            presetRows.Add(new LabelRow(label) { SavedEntry = label });
    }

    private async void ApplyChangesClicked(object? sender, RoutedEventArgs e) => await ApplyDefaultChangesAsync();

    private async Task<bool> ApplyDefaultChangesAsync()
    {
        if (profileRepository is not { } profile || githubToken is not { } token
            || SelectedRepository is not null || !PresetGrid.CommitEdit())
            return false;

        if (presetRows.Any(row => row.IsNew))
        {
            ResultText.Text = "Enter a name for each label.";
            return false;
        }

        if (presetRows.Select(row => row.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count() != presetRows.Count)
        {
            ResultText.Text = "Each label needs a unique name.";
            return false;
        }

        var retained = presetRows.Select(row => row.SavedEntry).ToHashSet();
        var edits = presetRows.Select(row => new LabelChange(row.Entry, row.SavedEntry))
            .Where(change => change.Operation != LabelOperation.Unchanged)
            .Concat(savedLabels.Where(label => !retained.Contains(label)).Select(label => new LabelChange(null, label)));
        var plan = LabelPlan.ForProfile(savedLabels, edits);
        if (plan.Failure is { } failure)
        {
            ResultText.Text = failure;
            return false;
        }

        return await WriteLabelsAsync(profile, plan, savedLabels, token, savingDefaults: true);
    }

    private async void ApplyClicked(object? sender, RoutedEventArgs e)
    {
        if (!ApplyButton.IsEnabled || githubToken is not { } token || SelectedRepository is not { } repository
            || repositoryLabels is not { } preview || comparisonPlan is not { Failure: null }
            || !SameRepository(repository.FullName, previewRepositoryName))
            return;

        if (pendingApplyPlan is not { } plan)
        {
            var selected = comparisonRows.Where(row => row.SelectedOperation is { AppliesChange: true })
                .Select(row => row.Change!).ToHashSet();
            var changes = comparisonPlan.Changes.Where(selected.Contains).ToArray();
            pendingApplyPlan = new LabelPlan(changes);
            ApplyButton.Classes.Add("confirm-apply");
            ApplyButton.Content = "Confirm Apply";
            var add = changes.Count(change => change.Operation == LabelOperation.Add);
            var modify = changes.Count(change => change.Operation == LabelOperation.Modify);
            var remove = changes.Count(change => change.Operation == LabelOperation.Remove);
            ResultText.Text = $"{repository.FullName} — Add {add}, modify {modify}, remove {remove}."
                + (remove > 0 ? " Removing labels also removes them from issues and pull requests." : "");
            return;
        }

        await WriteLabelsAsync(repository, plan, preview, token, savingDefaults: false);
    }

    private void ComparisonOperationChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(LabelRow.SelectedOperation))
            ResetApplyConfirmation();
    }

    private void ResetApplyConfirmation()
    {
        if (pendingApplyPlan is null)
            return;

        pendingApplyPlan = null;
        ApplyButton.Classes.Remove("confirm-apply");
        ApplyButton.Content = "Apply Labels";
        ResultText.Text = "";
    }

    private async Task<bool> WriteLabelsAsync(GitHubRepository repository, LabelPlan plan,
        IReadOnlyList<LabelPresetEntry> preview, string token, bool savingDefaults)
    {
        SetBusy(true);
        ApplyProgress.IsVisible = true;
        ResultText.Text = savingDefaults ? "Saving default labels…" : $"Applying labels to {repository.FullName}…";
        try
        {
            if (!savingDefaults && profileRepository is { } profile)
            {
                var currentDefaults = await repositories.ListLabelsAsync(profile, token, lifetime.Token);
                if (!savedLabels.ToHashSet().SetEquals(currentDefaults))
                {
                    if (HasDefaultEdits)
                    {
                        ResultText.Text = "The profile labels changed on GitHub. Refresh GitHub before applying.";
                    }
                    else
                    {
                        ReplaceDefaults(currentDefaults);
                        ResultText.Text = "The profile labels changed on GitHub. Review the refreshed comparison before applying.";
                    }
                    return false;
                }
            }

            var result = await repositories.ApplyAsync(repository, plan, preview, token, lifetime.Token);
            if (savingDefaults)
            {
                foreach (var change in result.Completed)
                {
                    if (change.Current is { } current)
                        savedLabels.Remove(current);
                    if (change.Desired is { } desired)
                    {
                        savedLabels.Add(desired);
                        presetRows.Single(row => row.Entry == desired).SavedEntry = desired;
                    }
                }
            }
            else if (result.Failure is null)
            {
                ClearRepositorySelection();
            }

            ResultText.Text = $"{repository.FullName}: {result.Summary} {result.Failure}".TrimEnd();
            return result.Failure is null;
        }
        catch (HttpRequestException error)
        {
            ResultText.Text = GitHubRepositoryService.DescribeFailure(error);
        }
        catch (JsonException)
        {
            ResultText.Text = "GitHub returned an unreadable label list.";
        }
        catch (InvalidDataException error)
        {
            ResultText.Text = error.Message;
        }
        catch (OperationCanceledException) when (!lifetime.IsCancellationRequested)
        {
            ResultText.Text = "GitHub took too long to respond.";
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested)
        {
        }
        finally
        {
            ApplyProgress.IsVisible = false;
            SetBusy(false);
            await RefreshRepositoryPreviewAsync(force: true);
            if (!savingDefaults && SelectedRepository is null)
                RepositoryPicker.Focus();
        }
        return false;
    }

    private bool HasDefaultEdits => presetRows.Count != savedLabels.Count
        || presetRows.Any(row => row.Entry != row.SavedEntry);

    private void SetBusy(bool value)
    {
        busy = value;
        UpdateControls();
    }

    private void UpdateControls()
    {
        var connected = loadedAccount is not null;
        ConnectPanel.IsVisible = !connected;
        MissingCliText.IsVisible = ready && !cliAvailable;
        GitHubTokenBox.IsEnabled = ready && !busy;
        ConnectCliButton.IsEnabled = ready && cliAvailable && !busy;
        UpdateTokenButton();
        ConnectionActions.IsVisible = RepositoryTarget.IsVisible = LabelWorkspace.IsVisible = WorkspaceActions.IsVisible = connected;
        RefreshGitHubButton.IsEnabled = SignOutButton.IsEnabled = ready && !busy;
        var comparing = SelectedRepository is not null;
        RepositoryPicker.IsVisible = !comparing;
        RepositoryChip.IsVisible = comparing;
        TargetRepositoryText.Text = SelectedRepository?.FullName;
        RepositoryPicker.IsEnabled = ready && !busy && profileRepository is not null;
        ClearRepositoryButton.IsEnabled = ready && !busy && comparing;
        PresetGrid.IsEnabled = ready && !busy && profileRepository is not null;
        PresetGrid.IsReadOnly = comparing;
        PresetGrid.Columns[3].IsVisible = comparing;
        PresetGrid.Columns[4].IsVisible = !comparing;
        AddLabelButton.IsVisible = ApplyChangesButton.IsVisible = !comparing;
        AddLabelButton.IsEnabled = PresetGrid.IsEnabled;
        var defaultsEdited = HasDefaultEdits;
        ApplyChangesButton.IsEnabled = PresetGrid.IsEnabled && (cellEditor is not null || defaultsEdited);
        ApplyChangesButton.Classes.Set("accent", defaultsEdited ||
            (cellEditor is { DataContext: LabelRow label } editor && EditedLabel(label, editor, PresetGrid.CurrentColumn) != label.Entry));
        CancelButton.Content = comparing ? "Cancel" : "Discard";
        CancelButton.IsEnabled = PresetGrid.IsEnabled && (comparing || cellEditor is not null || defaultsEdited);
        ApplyButton.IsVisible = comparing;
        ApplyButton.IsEnabled = PresetGrid.IsEnabled && comparisonPlan is { Failure: null }
            && SameRepository(SelectedRepository?.FullName, previewRepositoryName);
        if (!ApplyButton.IsEnabled)
            ResetApplyConfirmation();
        GridHeading.Text = comparing ? "Label comparison" : "Default labels";
    }
}
