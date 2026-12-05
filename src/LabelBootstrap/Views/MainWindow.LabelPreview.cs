using System.Text.Json;
using LabelBootstrap.Models;
using LabelBootstrap.Services;
using LabelBootstrap.ViewModels;

namespace LabelBootstrap.Views;

public partial class MainWindow
{
    private CancellationTokenSource? previewRequest;
    private string? previewRepositoryName;
    private IReadOnlyList<LabelPresetEntry>? repositoryLabels;
    private string? previewLoadMessage;
    private string? previewFailure;

    private async Task RefreshRepositoryPreviewAsync(bool force = false)
    {
        if (lifetime.IsCancellationRequested)
            return;

        var repository = SelectedRepository;
        if (!force && string.Equals(repository?.FullName, previewRepositoryName, StringComparison.OrdinalIgnoreCase))
        {
            UpdateControls();
            return;
        }

        previewRequest?.Cancel();
        previewRequest = null;
        previewRepositoryName = repository?.FullName;
        repositoryLabels = null;
        previewLoadMessage = null;

        if (repository is null || githubToken is not { } token)
        {
            RefreshLabelGrid();
            return;
        }

        using var request = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        previewRequest = request;
        previewLoadMessage = $"Loading labels from {repository.FullName}…";
        RefreshLabelGrid();

        IReadOnlyList<LabelPresetEntry>? loadedLabels = null;
        string? failure = null;
        try
        {
            loadedLabels = await repositories.ListLabelsAsync(repository, token, request.Token);
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested)
        {
            return;
        }
        catch (OperationCanceledException)
        {
            failure = "GitHub took too long to respond.";
        }
        catch (HttpRequestException error)
        {
            failure = GitHubRepositoryService.DescribeFailure(error);
        }
        catch (InvalidDataException error)
        {
            failure = error.Message;
        }
        catch (JsonException)
        {
            failure = "GitHub returned an unreadable label list.";
        }

        // A previous selection may finish after the user picks a different repository.
        if (previewRequest != request || request.IsCancellationRequested)
            return;

        previewRequest = null;
        repositoryLabels = loadedLabels;
        previewLoadMessage = failure is null ? null : $"{failure} Reselect the repository to retry the preview.";
        RefreshLabelGrid();
    }

    private void RefreshLabelGrid()
    {
        // Collection changes can end an active editor or detach a color picker.
        if (cellEditor is not null || colorFlyout is not null)
        {
            UpdateControls();
            return;
        }

        var plan = repositoryLabels is null ? null : LabelPlan.Create(
            savedPreset with { Labels = presetRows.Where(row => !row.IsNew).Select(row => row.PresetEntry!).ToArray() },
            repositoryLabels);
        previewFailure = plan?.Failure;
        PreviewStatus.Text = previewLoadMessage ?? previewFailure;
        PreviewStatus.IsVisible = PreviewStatus.Text is not null;

        var planIndex = 0;
        foreach (var row in presetRows)
        {
            var change = plan is { Failure: null } && !row.IsNew ? plan.Changes[planIndex++] : null;
            row.SetPreview(change?.Current, change?.Operation);
        }

        var visible = new List<LabelRow>(presetRows);
        if (repositoryLabels is not null)
        {
            var existingRows = labels.Where(row => !row.CanEdit).ToLookup(row => row.RepositoryEntry);
            var repositoryOnly = plan is { Failure: null }
                ? plan.Changes.Skip(planIndex).Select(change => change.Current!)
                : repositoryLabels;
            foreach (var entry in repositoryOnly.Distinct())
            {
                var row = existingRows[entry].FirstOrDefault() ?? new LabelRow(entry, fromRepository: true);
                row.SetPreview(entry, previewFailure is null ? LabelOperation.Remove : null);
                visible.Add(row);
            }

            visible = visible.OrderBy(row => row.IsNew)
                .ThenBy(row => row.DisplayName, StringComparer.OrdinalIgnoreCase)
                .ThenBy(row => row.DisplayName, StringComparer.Ordinal).ToList();
        }

        var selected = PresetGrid.SelectedItem as LabelRow;
        var visibleRows = visible.ToHashSet();
        for (var index = labels.Count - 1; index >= 0; index--)
        {
            if (!visibleRows.Contains(labels[index]))
                labels.RemoveAt(index);
        }

        for (var index = 0; index < visible.Count; index++)
        {
            var row = visible[index];
            if (index < labels.Count && labels[index] == row)
                continue;

            var currentIndex = labels.IndexOf(row);
            if (currentIndex >= 0)
                labels.RemoveAt(currentIndex);
            labels.Insert(index, row);
        }

        if (selected is not null && visibleRows.Contains(selected))
            PresetGrid.SelectedItem = selected;

        UpdateControls();
    }
}
