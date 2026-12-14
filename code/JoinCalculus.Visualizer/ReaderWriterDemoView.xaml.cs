using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;

namespace JoinCalculus.Visualizer;

public partial class ReaderWriterDemoView : UserControl
{
    private readonly ObservableCollection<string> _pending = new();
    private readonly ObservableCollection<string> _transitions = new();
    private readonly ObservableCollection<string> _events = new();
    private VisualReaderWriterLock? _readerWriter;
    private LockStateSnapshot _state = new(LockStateKind.Idle, 0, "Lock is idle");
    private bool _initialized;
    private bool _running;

    public ReaderWriterDemoView()
    {
        InitializeComponent();
        Loaded += OnLoaded;
    }

    public bool Fair { get; set; }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (_initialized)
        {
            return;
        }

        _initialized = true;
        PendingList.ItemsSource = _pending;
        TransitionList.ItemsSource = _transitions;
        EventList.ItemsSource = _events;

        if (Fair)
        {
            TitleText.Text = "Fair reader/writer lock";
            DescriptionText.Text =
                "Once a writer arrives while readers are active, the state changes to FewerReaders. " +
                "New readers block while existing readers drain, then the writer is admitted.";
            RuleText.Text = "(getWriter & readers) -> FewerReaders(n) -> drain -> idleWriter -> Writer";
        }
        else
        {
            TitleText.Text = "Reader/writer lock";
            DescriptionText.Text =
                "The queued Idle, Readers(n), and Writer messages are the lock's state. " +
                "New readers can continue joining while a writer is waiting.";
            RuleText.Text = "State messages: Idle | Readers(n) | Writer";
        }

        Reset();
    }

    private async void GetReaderButton_Click(object sender, RoutedEventArgs e)
    {
        await InvokeAsync("Acquire reader", GetCurrent().GetReader);
    }

    private async void ReleaseReaderButton_Click(object sender, RoutedEventArgs e)
    {
        await InvokeAsync("Release reader", GetCurrent().ReleaseReader);
    }

    private async void GetWriterButton_Click(object sender, RoutedEventArgs e)
    {
        await InvokeAsync("Acquire writer", GetCurrent().GetWriter);
    }

    private async void ReleaseWriterButton_Click(object sender, RoutedEventArgs e)
    {
        await InvokeAsync("Release writer", GetCurrent().ReleaseWriter);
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
            if (Fair)
            {
                await RunFairExampleAsync();
            }
            else
            {
                await RunStandardExampleAsync();
            }

            StateDetailText.Text = "Source example complete";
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

    private async Task RunStandardExampleAsync()
    {
        async Task WriterAsync()
        {
            await Task.Delay(500);
            await InvokeAsync("Writer acquire", GetCurrent().GetWriter);
            await Task.Delay(100);
            await InvokeAsync("Writer release", GetCurrent().ReleaseWriter);
        }

        async Task ReaderOneAsync()
        {
            await InvokeAsync("Reader 1 acquire", GetCurrent().GetReader);
            await Task.Delay(2000);
            await InvokeAsync("Reader 1 release", GetCurrent().ReleaseReader);
        }

        async Task ReaderTwoAsync()
        {
            await Task.Delay(1000);
            await InvokeAsync("Reader 2 acquire", GetCurrent().GetReader);
            await Task.Delay(100);
            await InvokeAsync("Reader 2 release", GetCurrent().ReleaseReader);
        }

        await Task.WhenAll(WriterAsync(), ReaderOneAsync(), ReaderTwoAsync());
    }

    private async Task RunFairExampleAsync()
    {
        async Task WriterAsync()
        {
            await Task.Delay(500);
            await InvokeAsync("Writer acquire", GetCurrent().GetWriter);
            await Task.Delay(100);
            await InvokeAsync("Writer release", GetCurrent().ReleaseWriter);
        }

        async Task ReaderOneAsync()
        {
            await InvokeAsync("Reader 1 acquire", GetCurrent().GetReader);
            await Task.Delay(2000);
            await InvokeAsync("Reader 1 release", GetCurrent().ReleaseReader);
        }

        async Task ReaderTwoAsync()
        {
            await Task.Delay(1000);
            await InvokeAsync("Reader 2 acquire first read", GetCurrent().GetReader);
            await Task.Delay(1000);
            await InvokeAsync("Reader 2 acquire second read", GetCurrent().GetReader);
            await InvokeAsync("Reader 2 release one read", GetCurrent().ReleaseReader);
            await InvokeAsync("Reader 2 release second read", GetCurrent().ReleaseReader);
        }

        await Task.WhenAll(WriterAsync(), ReaderOneAsync(), ReaderTwoAsync());
    }

    private async Task InvokeAsync(string description, Action action)
    {
        var item = $"{description}: waiting for chord";
        _pending.Add(item);
        AddEvent($"{description} called.");
        UpdateControls();

        try
        {
            await Task.Run(action);
            AddEvent($"{description} returned.");
        }
        catch (Exception ex)
        {
            AddEvent($"{description} failed: {ex.Message}");
        }
        finally
        {
            _pending.Remove(item);
            UpdateControls();
        }
    }

    private void Reset()
    {
        if (_pending.Count > 0)
        {
            return;
        }

        _readerWriter = new VisualReaderWriterLock(Fair);
        var current = _readerWriter;
        current.Transitioned += snapshot => Dispatcher.BeginInvoke(() =>
        {
            if (ReferenceEquals(_readerWriter, current))
            {
                RecordTransition(snapshot);
            }
        });

        _pending.Clear();
        _transitions.Clear();
        _events.Clear();
        RecordTransition(new LockStateSnapshot(LockStateKind.Idle, 0, "Lock initialized with an Idle message"));
        AddEvent($"{(Fair ? "FairReaderWriterLock" : "ReaderWriterLock")} visualizer reset.");
        UpdateControls();
    }

    private VisualReaderWriterLock GetCurrent()
    {
        return _readerWriter!;
    }

    private void RecordTransition(LockStateSnapshot snapshot)
    {
        _state = snapshot;
        _transitions.Add(snapshot.Description);
        AddEvent($"State -> {FormatState(snapshot)}: {snapshot.Description}");
        UpdateControls();
    }

    private static string FormatState(LockStateSnapshot snapshot)
    {
        return snapshot.Kind switch
        {
            LockStateKind.Readers => $"Readers({snapshot.Count})",
            LockStateKind.Draining => $"FewerReaders({snapshot.Count})",
            LockStateKind.Writer => "Writer",
            _ => "Idle"
        };
    }

    private void AddEvent(string message)
    {
        var entry = $"[{DateTime.Now:HH:mm:ss.fff}] {message}";
        _events.Add(entry);
        EventList.ScrollIntoView(entry);
    }

    private void UpdateControls()
    {
        StateText.Text = FormatState(_state);
        StateDetailText.Text = _state.Description;

        var canChangeManually = !_running;
        GetReaderButton.IsEnabled = canChangeManually &&
            (_state.Kind == LockStateKind.Idle || _state.Kind == LockStateKind.Readers);
        ReleaseReaderButton.IsEnabled = canChangeManually &&
            (_state.Kind == LockStateKind.Readers || _state.Kind == LockStateKind.Draining);
        GetWriterButton.IsEnabled = canChangeManually &&
            (_state.Kind == LockStateKind.Idle || _state.Kind == LockStateKind.Readers);
        ReleaseWriterButton.IsEnabled = canChangeManually && _state.Kind == LockStateKind.Writer;
        RunButton.IsEnabled = !_running && _pending.Count == 0;
        ResetButton.IsEnabled = !_running && _pending.Count == 0;
    }
}
