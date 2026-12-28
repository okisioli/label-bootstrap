using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Utils;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using LabelBootstrap.Models;

namespace LabelBootstrap.Views;

internal sealed class RepositoryPickerBox : AutoCompleteBox
{
    public RepositoryPickerBox()
    {
        TextSelector = (search, _) => search ?? string.Empty;
    }

    public event EventHandler<GitHubRepository>? RepositoryConfirmed;

    protected override Type StyleKeyOverride => typeof(AutoCompleteBox);

    protected override ISelectionAdapter? GetSelectionAdapterPart(INameScope nameScope)
    {
        if (SelectionAdapter is { } previousAdapter)
            previousAdapter.Commit -= SuggestionCommitted;

        var adapter = base.GetSelectionAdapterPart(nameScope);
        // Capture the highlight before AutoCompleteBox closes the popup and clears it.
        if (adapter is not null)
            adapter.Commit += SuggestionCommitted;

        return adapter;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (!e.Handled && IsEnabled && e.Key == Key.Enter)
        {
            // Enter can confirm the IME candidate while a suggestion is highlighted.
            if (e.Source is TextBox editor && editor.GetVisualDescendants().OfType<TextPresenter>()
                .Any(presenter => !string.IsNullOrEmpty(presenter.PreeditText)))
                return;

            if (e.KeyModifiers == KeyModifiers.None && (!IsDropDownOpen || SelectionAdapter?.SelectedItem is null)
                && Text?.Trim() is { Length: > 0 } search
                && ItemsSource?.OfType<GitHubRepository>().FirstOrDefault(repository =>
                    string.Equals(repository.FullName, search, StringComparison.OrdinalIgnoreCase)) is { } match)
            {
                SetCurrentValue(IsDropDownOpenProperty, false);
                e.Handled = true;
                RepositoryConfirmed?.Invoke(this, match);
                return;
            }
        }

        base.OnKeyDown(e);
    }

    private void SuggestionCommitted(object? sender, RoutedEventArgs e)
    {
        if (IsDropDownOpen && SelectionAdapter?.SelectedItem is GitHubRepository repository)
            Dispatcher.UIThread.Post(() => RepositoryConfirmed?.Invoke(this, repository));
    }
}
