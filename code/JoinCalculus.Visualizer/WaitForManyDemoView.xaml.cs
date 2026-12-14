using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;

namespace JoinCalculus.Visualizer;

public partial class WaitForManyDemoView : UserControl
{
    private const int RequiredSignals = 2;
    private readonly ObservableCollection<string> _signals = new();
    private readonly ObservableCollection<string> _waits = new();
    private readonly ObservableCollection<string> _matches = new();
    private readonly ObservableCollection<string> _events = new();
    private VisualWaitForMany? _waitForMany;
    private bool _running;
    private int _signalSequence;
    private int _waitSequence;

    public WaitForManyDemoView()
    {
        InitializeComponent();
        SignalList.ItemsSource = _signals;
        WaitList.ItemsSource = _waits;
        MatchList.ItemsSource = _matches;
        EventList.ItemsSource = _events;
        Loaded += (_, _) => Reset();
    }

    private void SignalButton_Click(object sender, RoutedEventArgs e)
    {
        Signal();
    }

    private async void WaitButton_Click(object sender, RoutedEventArgs e)
    {
        await WaitAsync();
    }

    private async void RunButton_Click(object sender, RoutedEventArgs e)
    {
        if (_waits.Count > 0)
        {
            return;
        }

        Reset();
        _running = true;
        UpdateControls();

        try
        {
            var waiting = WaitAsync();
            var first = DelayedSignalAsync(100);
            var second = DelayedSignalAsync(200);
            await Task.WhenAll(waiting, first, second);
            StatusText.Text = "Wait released after 2 signals";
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

    private async Task DelayedSignalAsync(int delay)
    {
        await Task.Delay(delay);
        Signal();
    }

    private void Signal()
    {
        var label = $"Signal #{++_signalSequence}";
        _signals.Add(label);
        AddEvent($"{label} queued.");
        _waitForMany!.Signal();
        UpdateControls();
    }

    private async Task WaitAsync()
    {
        var label = $"Wait #{++_waitSequence}";
        _waits.Add($"{label}: blocked");
        AddEvent($"{label} started.");
        UpdateControls();

        var model = _waitForMany!;
        await Task.Run(model.Wait);
        AddEvent($"{label} returned.");
        UpdateControls();
    }

    private void Reset()
    {
        if (_waits.Count > 0)
        {
            return;
        }

        _waitForMany = new VisualWaitForMany(RequiredSignals);
        var current = _waitForMany;
        current.Matched += () => Dispatcher.BeginInvoke(() =>
        {
            if (ReferenceEquals(_waitForMany, current))
            {
                CompleteWait();
            }
        });

        _signals.Clear();
        _waits.Clear();
        _matches.Clear();
        _events.Clear();
        _signalSequence = 0;
        _waitSequence = 0;
        StatusText.Text = "Ready for one Wait and two Signals";
        AddEvent("WaitForMany visualizer reset.");
        UpdateControls();
    }

    private void CompleteWait()
    {
        var consumedSignals = _signals.Take(RequiredSignals).ToList();
        var wait = _waits.FirstOrDefault();
        foreach (var signal in consumedSignals)
        {
            _signals.Remove(signal);
        }

        if (wait is not null)
        {
            _waits.Remove(wait);
            _matches.Add($"{wait.Split(':')[0]} + {string.Join(" + ", consumedSignals)}");
        }

        AddEvent($"Chord matched one Wait with {consumedSignals.Count} Signals.");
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
        SignalButton.IsEnabled = !_running;
        WaitButton.IsEnabled = !_running;
        RunButton.IsEnabled = !_running && _waits.Count == 0;
        ResetButton.IsEnabled = !_running && _waits.Count == 0;
        StatusText.Text = $"{_signals.Count}/{RequiredSignals} Signals queued; {_waits.Count} Wait blocked";
    }
}
