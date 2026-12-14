using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;

namespace JoinCalculus.Visualizer;

public partial class JoinManyDemoView : UserControl
{
    private const int RequiredCallers = 3;
    private readonly ObservableCollection<string> _pending = new();
    private readonly ObservableCollection<string> _matches = new();
    private readonly ObservableCollection<string> _events = new();
    private VisualJoinMany? _joinMany;
    private bool _running;
    private int _sequence;

    public JoinManyDemoView()
    {
        InitializeComponent();
        PendingList.ItemsSource = _pending;
        MatchList.ItemsSource = _matches;
        EventList.ItemsSource = _events;
        Loaded += (_, _) => Reset();
    }

    private async void JoinButton_Click(object sender, RoutedEventArgs e)
    {
        await JoinAsync();
    }

    private async void RunButton_Click(object sender, RoutedEventArgs e)
    {
        if (_pending.Count > 0)
        {
            return;
        }

        Reset();
        _running = true;
        UpdateControls();

        try
        {
            await Task.WhenAll(
                DelayedJoinAsync(400),
                DelayedJoinAsync(200),
                DelayedJoinAsync(700));
            StatusText.Text = "All three callers released";
        }
        finally
        {
            _running = false;
            UpdateControls();
        }
    }

    private void ResetButton_Click(object sender, RoutedEventArgs e)
    {
        Reset();
    }

    private async Task DelayedJoinAsync(int delay)
    {
        await Task.Delay(delay);
        await JoinAsync();
    }

    private async Task JoinAsync()
    {
        var label = $"Caller #{++_sequence}";
        _pending.Add($"{label}: waiting");
        AddEvent($"{label} reached the barrier.");
        UpdateControls();

        var model = _joinMany!;
        await Task.Run(model.Join);
        AddEvent($"{label} returned from Join.");
        UpdateControls();
    }

    private void Reset()
    {
        if (_pending.Count > 0)
        {
            return;
        }

        _joinMany = new VisualJoinMany(RequiredCallers);
        var current = _joinMany;
        current.Matched += () => Dispatcher.BeginInvoke(() =>
        {
            if (ReferenceEquals(_joinMany, current))
            {
                ReleaseGroup();
            }
        });

        _pending.Clear();
        _matches.Clear();
        _events.Clear();
        _sequence = 0;
        StatusText.Text = "Waiting for 3 callers";
        AddEvent("JoinMany visualizer reset.");
        UpdateControls();
    }

    private void ReleaseGroup()
    {
        var callers = _pending.Take(RequiredCallers).ToList();
        foreach (var caller in callers)
        {
            _pending.Remove(caller);
        }

        _matches.Add($"Group: {string.Join(", ", callers.Select(item => item.Split(':')[0]))}");
        AddEvent($"Chord matched and released {callers.Count} callers.");
        UpdateControls();
    }

    private void AddEvent(string message)
    {
        var entry = $"[{DateTime.Now:HH:mm:ss.fff}] {message}";
        _events.Add(entry);
        EventList.ScrollIntoView(entry);
    }

    private void UpdateControls()
    {
        JoinButton.IsEnabled = !_running;
        RunButton.IsEnabled = !_running && _pending.Count == 0;
        ResetButton.IsEnabled = !_running && _pending.Count == 0;
        StatusText.Text = _pending.Count == 0
            ? "Waiting for 3 callers"
            : $"{_pending.Count} of {RequiredCallers} callers waiting";
    }
}
