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
    private LabelRow[] comparisonRows = [];
    private string? previewLoadMessage;
    private LabelPlan? comparisonPlan;

    private async Task RefreshRepositoryPreviewAsync(bool force = false)
    {
        if (lifetime.IsCancellationRequested)
            return;

        var repository = SelectedRepository;
        var sameTarget = SameRepository(repository?.FullName, previewRepositoryName);
        if (!force && sameTarget)
        {
            UpdateControls();
            return;
        }

        var suppressed = sameTarget
            ? comparisonRows.Where(row => row.SelectedOperation is { AppliesChange: false })
                .Select(row => (row.Change!.Desired, row.Change.Current)).ToHashSet()
            : [];
        previewRequest?.Cancel();
        previewRequest = null;
        previewRepositoryName = repository?.FullName;
        repositoryLabels = null;
        previewLoadMessage = null;
        comparisonPlan = null;
        comparisonRows = [];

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
        previewLoadMessage = failure is null ? null : $"{failure} Clear and reselect the repository to retry the preview.";
        if (loadedLabels is not null)
        {
            comparisonPlan = LabelPlan.Create(savedLabels, loadedLabels);
            comparisonRows = comparisonPlan.Changes
                .Select(change => new LabelRow(change, !suppressed.Contains((change.Desired, change.Current))))
                .OrderBy(row => row.Name, StringComparer.OrdinalIgnoreCase)
                .ToArray();
            foreach (var row in comparisonRows)
                row.PropertyChanged += ComparisonOperationChanged;
        }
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

        PreviewStatus.Text = previewLoadMessage ?? comparisonPlan?.Failure;
        PreviewStatus.IsVisible = PreviewStatus.Text is not null;

        var visible = SelectedRepository is null
            ? presetRows.OrderBy(row => row.IsNew).ThenBy(row => row.Name, StringComparer.OrdinalIgnoreCase).ToList()
            : comparisonRows.ToList();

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
