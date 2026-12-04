using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Text.Json;
using System.Windows.Input;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Xaml.Interactivity;
using LabelBootstrap.Models;
using LabelBootstrap.Services;
using LabelBootstrap.ViewModels;
using Okisioli.Teacups.Auth.GitHub;
using Okisioli.Teacups.UI.Behaviors.Avalonia;

namespace LabelBootstrap.Views;

public partial class MainWindow : Window
{
    private readonly GitHubCliAuthentication authentication;
    private readonly GitHubRepositoryService repositories;
    private readonly PresetStore presets;
    private readonly GitHubConnectionPreference connectionPreference;
    private readonly CancellationTokenSource lifetime = new();
    private readonly ObservableCollection<LabelRow> editor = [];

    private LabelPreset savedPreset = new([]);
    private CancellationTokenSource? signInCancellation;
    private string? githubToken;
    private string? loadedAccount;
    private bool ready;
    private bool presetLoaded;
    private bool editing;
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
        Interaction.GetBehaviors(PresetList).Add(new ListBoxDoubleClickBehavior
        {
            Command = new EditLabelsCommand(this)
        });
        EditorList.ItemsSource = editor;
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
            savedPreset = (await presets.LoadAsync(lifetime.Token)) with { ForceLowercase = true, ForceHyphens = true };
            presetLoaded = true;
            ShowPreset();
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
        if (loadedAccount is null || busy || editing)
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

    private void RepositoryChanged(object? sender, RoutedEventArgs e)
    {
        if (ready)
            UpdateControls();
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

    private void EditClicked(object? sender, RoutedEventArgs e) => BeginEdit();

    private bool CanEdit => ready && !busy && !editing;

    private void BeginEdit()
    {
        if (!CanEdit)
            return;

        editor.Clear();
        foreach (var label in savedPreset.Labels)
            editor.Add(LabelRow.FromPreset(label));
        ResultText.Text = "";
        SetEditing(true);
    }

    private void CancelEditClicked(object? sender, RoutedEventArgs e)
    {
        if (editing && !busy)
            SetEditing(false);
    }

    private void AddLabelClicked(object? sender, RoutedEventArgs e) => editor.Add(new LabelRow());

    private void RemoveLabelClicked(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: LabelRow label })
            editor.Remove(label);
    }

    private async void SaveLabelsClicked(object? sender, RoutedEventArgs e) => await SaveLabelsAsync();

    private async void EditorTextSubmitted(object? sender, TextSubmittedEventArgs e) => await SaveLabelsAsync();

    private async Task SaveLabelsAsync()
    {
        if (!editing || busy)
            return;

        SetBusy(true);
        try
        {
            var next = new LabelPreset(editor.Select(row => row.ToPreset()).ToArray());
            await presets.SaveAsync(next, lifetime.Token);
            savedPreset = next;
            presetLoaded = true;
            ShowPreset();
            SetEditing(false);
            ResultText.Text = "Label preset saved.";
        }
        catch (Exception error) when (error is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            ResultText.Text = $"Could not save the preset. {error.Message}";
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested)
        {
        }
        finally
        {
            SetBusy(false);
        }
    }

    private async void ApplyClicked(object? sender, RoutedEventArgs e)
    {
        if (githubToken is not { } token || SelectedRepository is not { } repository)
            return;

        SetBusy(true);
        ResultText.Text = $"Applying labels to {repository.FullName}…";
        try
        {
            var result = await repositories.ApplyAsync(repository, savedPreset, token, lifetime.Token);
            var changes = $"Added {result.Created}, updated {result.Updated}, deleted {result.Deleted}.";
            ResultText.Text = result.Failure is null
                ? $"{repository.FullName}: {changes}"
                : $"{repository.FullName}: {changes} {result.Failure} You can retry Apply Labels.";
        }
        catch (HttpRequestException error)
        {
            ResultText.Text = GitHubRepositoryService.DescribeFailure(error);
        }
        catch (JsonException)
        {
            ResultText.Text = "GitHub returned an unreadable label list.";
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
            SetBusy(false);
        }
    }

    private void ShowPreset() => PresetList.ItemsSource = savedPreset.EffectiveLabels().Select(LabelRow.FromPreset).ToArray();

    private void SetEditing(bool value)
    {
        editing = value;
        PresetList.IsVisible = !value;
        EditorScroll.IsVisible = value;
        FormatOptions.IsVisible = value;
        MainActions.IsVisible = !value;
        EditorActions.IsVisible = value;
        UpdateControls();
    }

    private void SetBusy(bool value)
    {
        busy = value;
        UpdateControls();
    }

    private void UpdateControls()
    {
        ConnectButton.Content = loadedAccount is null ? "Sign in to GitHub" : "Refresh GitHub";
        ConnectButton.IsEnabled = ready && !busy && !editing;
        SignOutButton.IsVisible = loadedAccount is not null;
        SignOutButton.IsEnabled = ConnectButton.IsEnabled;
        RepositoryPicker.IsEnabled = ready && !busy && !editing && githubToken is not null;
        ClearRepositoryButton.IsEnabled = RepositoryPicker.IsEnabled
            && (RepositoryPicker.SelectedItem is not null || !string.IsNullOrEmpty(RepositoryPicker.Text));
        EditButton.IsEnabled = CanEdit;
        SaveButton.IsEnabled = !busy;
        EditorScroll.IsEnabled = !busy;
        FormatOptions.IsEnabled = !busy;
        EditorActions.IsEnabled = !busy;
        ApplyButton.IsEnabled = ready && !busy && presetLoaded && githubToken is not null
            && SelectedRepository is not null;
    }

    private sealed class EditLabelsCommand(MainWindow window) : ICommand
    {
        public event EventHandler? CanExecuteChanged
        {
            add { }
            remove { }
        }

        public bool CanExecute(object? parameter) => window.CanEdit;

        public void Execute(object? parameter) => window.BeginEdit();
    }
}
