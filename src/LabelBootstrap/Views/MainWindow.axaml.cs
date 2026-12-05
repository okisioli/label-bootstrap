using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using LabelBootstrap.Models;
using LabelBootstrap.Services;
using LabelBootstrap.ViewModels;
using Okisioli.Teacups.Connect.GitHub;

namespace LabelBootstrap.Views;

public partial class MainWindow : Window
{
    private readonly GitHubCliAuthentication authentication;
    private readonly GitHubRepositoryService repositories;
    private readonly PresetStore presets;
    private readonly GitHubConnectionPreference connectionPreference;
    private readonly CancellationTokenSource lifetime = new();
    private readonly ObservableCollection<LabelRow> labels = [];
    private readonly List<LabelRow> presetRows = [];

    private LabelPreset savedPreset = new([]);
    private LabelPreset startupPreset = new([]);
    private CancellationTokenSource? signInCancellation;
    private string? githubToken;
    private string? loadedAccount;
    private bool ready;
    private bool presetLoaded;
    private TextBox? cellEditor;
    private LabelRow? newLabel;
    private Flyout? colorFlyout;
    private bool cancelColorEdit;
    private bool busy;

    public MainWindow() : this(new GitHubCliAuthentication(), new GitHubRepositoryService(),
        new PresetStore(), new GitHubConnectionPreference()) { }

    internal MainWindow(GitHubCliAuthentication authentication, GitHubRepositoryService repositories,
        PresetStore presets, GitHubConnectionPreference connectionPreference)
    {
        this.authentication = authentication;
        this.repositories = repositories;
        this.presets = presets;
        this.connectionPreference = connectionPreference;
        InitializeComponent();
        PresetGrid.ItemsSource = labels;
        PresetGrid.AddHandler(PointerPressedEvent, LabelGridPointerPressed, RoutingStrategies.Tunnel);
        PresetGrid.AddHandler(KeyDownEvent, LabelGridKeyDown, RoutingStrategies.Tunnel);
        Opened += OnOpened;
        Closed += (_, _) => lifetime.Cancel();
        UpdateControls();
    }

    private async void OnOpened(object? sender, EventArgs e)
    {
        Opened -= OnOpened;
        SetBusy(true);
        try
        {
            startupPreset = (await presets.LoadAsync(lifetime.Token)) with { ForceLowercase = true, ForceHyphens = true };
            savedPreset = startupPreset;
            presetLoaded = true;
            foreach (var label in savedPreset.Labels)
                presetRows.Add(new LabelRow(label));
            RefreshLabelGrid();
        }
        catch (Exception error) when (error is JsonException or InvalidDataException or IOException or UnauthorizedAccessException)
        {
            ResultText.Text = $"Could not load the saved preset. {error.Message}";
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested)
        {
            return;
        }
        finally
        {
            ready = true;
            SetBusy(false);
        }

        if (connectionPreference.IsSignedOut)
            ConnectionText.Text = "Signed out of Label Bootstrap.";
        else if (!lifetime.IsCancellationRequested)
            await ConnectAsync(allowBrowserSignIn: false);
    }

    private async void ConnectClicked(object? sender, RoutedEventArgs e) =>
        await ConnectAsync(allowBrowserSignIn: true);

    private async Task ConnectAsync(bool allowBrowserSignIn)
    {
        SetBusy(true);
        SignInPanel.IsVisible = false;
        ConnectionError.IsVisible = false;
        ConnectionText.Text = "Checking GitHub CLI…";
        using var connection = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        connection.CancelAfter(TimeSpan.FromMinutes(15));
        try
        {
            var account = await authentication.GetLoginAsync(connection.Token);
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
                ConnectionText.Text = "Sign in to find repositories.";
                return;
            }

            ConnectionText.Text = $"Signed in as @{account}. Loading repositories…";
            var token = await authentication.GetAccessTokenAsync(connection.Token);
            var choices = await repositories.ListWritableRepositoriesAsync(token, connection.Token);
            if (allowBrowserSignIn)
                connectionPreference.ResumeSignIn();

            var sameAccount = loadedAccount == account;
            var selection = sameAccount ? SelectedRepository : null;
            var search = sameAccount ? RepositoryPicker.Text : "";
            loadedAccount = account;
            githubToken = token;
            RepositoryPicker.ItemsSource = choices;
            RepositoryPicker.SelectedItem = choices.FirstOrDefault(repository => repository.FullName == selection?.FullName);
            RepositoryPicker.Text = search;
            ConnectionText.Text = choices.Length == 0
                ? $"Signed in as @{account}. No repositories with write access were found."
                : $"Signed in as @{account}.";
        }
        catch (GitHubCliException error)
        {
            ClearConnection();
            ConnectionText.Text = "";
            ReportConnectionError(error.IsMissing
                ? "GitHub CLI (gh) was not found. Install it and try signing in again."
                : error.Message);
        }
        catch (HttpRequestException error)
        {
            ClearConnection();
            ConnectionText.Text = "";
            ReportConnectionError(GitHubRepositoryService.DescribeFailure(error));
        }
        catch (JsonException)
        {
            ClearConnection();
            ConnectionText.Text = "";
            ReportConnectionError("GitHub returned an unreadable repository list.");
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            ClearConnection();
            ConnectionText.Text = "";
            ReportConnectionError("Could not save your GitHub connection preference.");
        }
        catch (OperationCanceledException) when (!lifetime.IsCancellationRequested)
        {
            ConnectionText.Text = loadedAccount is { } account ? $"Signed in as @{account}." : "Sign-in stopped.";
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

    private void SignOutClicked(object? sender, RoutedEventArgs e)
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
    }

    private GitHubRepository? SelectedRepository =>
        RepositoryPicker.SelectedItem is GitHubRepository repository
        && string.Equals(RepositoryPicker.Text, repository.FullName, StringComparison.OrdinalIgnoreCase)
            ? repository
            : null;

    private void ClearRepositoryClicked(object? sender, RoutedEventArgs e)
    {
        ClearRepositorySelection();
        RepositoryPicker.Focus();
        UpdateControls();
    }

    private void ClearRepositorySelection()
    {
        RepositoryPicker.IsDropDownOpen = false;
        RepositoryPicker.SelectedItem = null;
        RepositoryPicker.Text = "";
    }

    private async void RepositoryChanged(object? sender, RoutedEventArgs e)
    {
        if (ready && !busy)
            await RefreshRepositoryPreviewAsync();
    }

    private void ClearConnection()
    {
        loadedAccount = null;
        githubToken = null;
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
        cellEditor?.SelectAll();
        UpdateControls();
    }

    private void LabelGridPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.Source is Visual visual
            && visual.FindAncestorOfType<DataGridRow>(includeSelf: true)?.DataContext is LabelRow { CanEdit: false })
        {
            e.Handled = true;
        }
    }

    private void LabelGridSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (PresetGrid.SelectedItem is not LabelRow { CanEdit: false } repositoryRow)
            return;

        var index = labels.IndexOf(repositoryRow);
        var previous = e.RemovedItems.OfType<LabelRow>().FirstOrDefault(row => row.CanEdit);
        var previousIndex = previous is null ? -1 : labels.IndexOf(previous);
        if (previousIndex < 0 || index < 0)
        {
            PresetGrid.SelectedItem = null;
            return;
        }

        // Let keyboard navigation pass through GitHub-only rows.
        var step = index > previousIndex ? 1 : -1;
        for (index += step; index >= 0 && index < labels.Count; index += step)
        {
            if (labels[index].CanEdit)
            {
                PresetGrid.SelectedItem = labels[index];
                return;
            }
        }

        PresetGrid.SelectedItem = previous;
    }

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
        if (e.EditAction != DataGridEditAction.Commit || e.Row.DataContext is not LabelRow { PresetEntry: { } preset } label
            || e.EditingElement is not TextBox textBox)
            return;

        var text = textBox.Text?.Trim() ?? "";
        var entry = e.Column == PresetGrid.Columns[1]
            ? preset with { Name = text }
            : preset with { Description = text };

        UpdateLabel(label, entry);
    }

    private void LabelCellEditEnded(object? sender, DataGridCellEditEndedEventArgs e)
    {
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
            newLabel = new LabelRow(new LabelPresetEntry("", "808080"));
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

        if (!cancelColorEdit && view.DataContext is LabelRow { PresetEntry: { } preset } label
            && view.Color != label.Color)
        {
            var color = view.Color;
            UpdateLabel(label, preset with { Color = $"{color.R:X2}{color.G:X2}{color.B:X2}" });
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
        if (entry == label.PresetEntry)
            return;

        label.Update(entry);
        if (label == newLabel && !label.IsNew)
            newLabel = null;
        ResultText.Text = "";
        UpdateControls();
    }

    private void SaveChangesClicked(object? sender, RoutedEventArgs e)
    {
        if (PresetGrid.CommitEdit())
            TrySavePreset();
    }

    private void UndoChangesClicked(object? sender, RoutedEventArgs e)
    {
        PresetGrid.CancelEdit();
        newLabel = null;
        presetRows.Clear();
        foreach (var label in startupPreset.Labels)
            presetRows.Add(new LabelRow(label));

        ResultText.Text = "Restored the preset from when the app opened.";
        RefreshLabelGrid();
    }

    private bool HasChangesComparedTo(LabelPreset preset) =>
        !presetRows.Select(row => row.PresetEntry).SequenceEqual(preset.Labels);

    private bool TrySavePreset()
    {
        var next = savedPreset with { Labels = presetRows.Select(row => row.PresetEntry!).ToArray() };
        try
        {
            presets.Save(next);
            savedPreset = next;
            ResultText.Text = "Label preset saved.";
            UpdateControls();
            return true;
        }
        catch (Exception error) when (error is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            ResultText.Text = $"Could not save the preset. {error.Message}";
            return false;
        }
    }

    private async void ApplyClicked(object? sender, RoutedEventArgs e)
    {
        if (githubToken is not { } token || SelectedRepository is not { } repository
            || repositoryLabels is not { } preview || previewFailure is not null
            || !string.Equals(repository.FullName, previewRepositoryName, StringComparison.OrdinalIgnoreCase)
            || !PresetGrid.CommitEdit() || !TrySavePreset())
            return;

        SetBusy(true);
        ApplyProgress.IsVisible = true;
        ResultText.Text = $"Applying labels to {repository.FullName}…";
        try
        {
            var result = await repositories.ApplyAsync(repository, savedPreset, preview, token, lifetime.Token);
            var changes = $"Added {result.Created}, updated {result.Updated}, deleted {result.Deleted}.";
            ResultText.Text = result.Failure is null
                ? $"{repository.FullName}: {changes}"
                : $"{repository.FullName}: {changes} {result.Failure}";
            if (result.Failure is null)
                ClearRepositorySelection();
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
            ResultText.Text = "GitHub took too long to respond. You can retry Apply Labels.";
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested)
        {
        }
        finally
        {
            ApplyProgress.IsVisible = false;
            SetBusy(false);
            await RefreshRepositoryPreviewAsync(force: true);
        }
    }

    private void SetBusy(bool value)
    {
        busy = value;
        UpdateControls();
    }

    private void UpdateControls()
    {
        ConnectButton.Content = loadedAccount is null ? "Sign in to GitHub" : "Refresh GitHub";
        ConnectButton.IsEnabled = ready && !busy;
        SignOutButton.IsVisible = loadedAccount is not null;
        SignOutButton.IsEnabled = ConnectButton.IsEnabled;
        RepositoryPicker.IsEnabled = ready && !busy && githubToken is not null;
        ClearRepositoryButton.IsEnabled = RepositoryPicker.IsEnabled
            && (RepositoryPicker.SelectedItem is not null || !string.IsNullOrEmpty(RepositoryPicker.Text));
        PresetGrid.IsEnabled = ready && !busy && presetLoaded;
        AddLabelButton.IsEnabled = PresetGrid.IsEnabled;
        SaveChangesButton.IsEnabled = PresetGrid.IsEnabled
            && (cellEditor is not null || HasChangesComparedTo(savedPreset));
        UndoChangesButton.IsEnabled = PresetGrid.IsEnabled
            && (cellEditor is not null || HasChangesComparedTo(startupPreset));
        ApplyButton.IsEnabled = ready && !busy && presetLoaded && githubToken is not null
            && repositoryLabels is not null && previewFailure is null
            && string.Equals(SelectedRepository?.FullName, previewRepositoryName, StringComparison.OrdinalIgnoreCase);
    }

}
