using System.ComponentModel;
using System.Windows;
using PstSearch.App.ViewModels;

namespace PstSearch.App;

public partial class MainWindow : Window
{
    private bool _closingAfterIndexing;

    public MainWindow()
    {
        InitializeComponent();
    }

    private MainViewModel ViewModel => (MainViewModel)DataContext;

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        SearchBox.Focus();
        ViewModel.OnLoaded();
    }

    private void OnClosing(object? sender, CancelEventArgs e)
    {
        if (ViewModel.IsIndexing && !_closingAfterIndexing)
        {
            // Stop indexing gracefully (progress is committed), then close.
            e.Cancel = true;
            _closingAfterIndexing = true;
            Title = "Wyszukiwarka PST – zapisywanie postępu indeksowania…";
            ViewModel.PropertyChanged += (_, args) =>
            {
                if (args.PropertyName == nameof(MainViewModel.IsIndexing) && !ViewModel.IsIndexing)
                    Dispatcher.BeginInvoke(Close);
            };
            ViewModel.StopIndexingCommand.Execute(null);
            return;
        }
        ViewModel.Dispose();
    }
}
