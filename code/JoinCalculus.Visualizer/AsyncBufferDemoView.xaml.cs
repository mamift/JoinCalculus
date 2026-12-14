using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;

namespace JoinCalculus.Visualizer;

public partial class AsyncBufferDemoView : UserControl
{
    private readonly ObservableCollection<PendingPut> _puts = new();
    private readonly ObservableCollection<PendingGet> _gets = new();
    private readonly ObservableCollection<string> _matches = new();
    private readonly ObservableCollection<string> _events = new();
    private VisualJoinAsyncBuffer? _buffer;
    private bool _initialized;
    private bool _isRunning;
    private int _putSequence;
    private int _getSequence;
    private string _exampleName = "AsyncBuffer";

    public AsyncBufferDemoView()
    {
        InitializeComponent();
        Loaded += OnLoaded;
    }

    public string Scenario { get; set; } = "Basic";

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (_initialized)
        {
            return;
        }

        _initialized = true;
        PutQueueList.ItemsSource = _puts;
        WaitingGetList.ItemsSource = _gets;
        MatchList.ItemsSource = _matches;
        EventLogList.ItemsSource = _events;

        if (string.Equals(Scenario, "Detailed", StringComparison.OrdinalIgnoreCase))
        {
            _exampleName = "AsyncBufferDetailed";
            TitleText.Text = "Detailed async buffer trace";
            DescriptionText.Text =
                "Runs the three-thread timing from 1_AsyncBufferDetailed.cs. " +
                "Queued Put messages are consumed by blocked Get calls in FIFO order.";
            RunButton.Content = "Run detailed trace";
        }
        else
        {
            TitleText.Text = "Asynchronous buffer";
            DescriptionText.Text =
                "Put is asynchronous and can queue a value. Get is synchronous and waits " +
                "until a Put message is available to complete the chord.";
            RunButton.Content = "Run basic example";
        }

        ResetDemo();
    }

    private void PutButton_Click(object sender, RoutedEventArgs e)
    {
        if (!int.TryParse(PutValueText.Text, out var value))
        {
            StatusText.Text = "Enter an integer value.";
            return;
        }

        Put(value);
    }

    private async void GetButton_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            await GetAsync();
        }
        catch (Exception ex)
        {
            AddEvent($"ERROR: {ex.Message}");
        }
    }

    private async void RunButton_Click(object sender, RoutedEventArgs e)
    {
        if (_gets.Count > 0)
        {
            return;
        }

        ResetDemo();
        _isRunning = true;
        UpdateControls();
        StatusText.Text = $"Running {_exampleName}...";

        try
        {
            if (string.Equals(Scenario, "Detailed", StringComparison.OrdinalIgnoreCase))
            {
                await RunDetailedExampleAsync();
            }
            else
            {
                await RunBasicExampleAsync();
            }

            StatusText.Text = "Example complete";
            AddEvent("Example complete.");
        }
        catch (Exception ex)
        {
            StatusText.Text = "Example failed";
            AddEvent($"ERROR: {ex}");
        }
        finally
        {
            _isRunning = false;
            UpdateControls();
        }
    }

    private void ResetButton_Click(object sender, RoutedEventArgs e)
    {
        ResetDemo();
    }

    private async Task RunBasicExampleAsync()
    {
        async Task ProducerOneAsync()
        {
            Put(1);
            Put(2);
            await Task.Delay(200);
            AddEvent("Producer 1 slept for 200 ms.");
            Put(3);
        }

        async Task ProducerTwoAsync()
        {
            Put(11);
            Put(12);
            await Task.Delay(200);
            AddEvent("Producer 2 slept for 200 ms.");
            Put(13);
        }

        async Task ConsumerAsync()
        {
            await Task.Delay(100);
            AddEvent("Consumer woke after 100 ms.");
            for (var index = 0; index < 6; index++)
            {
                await GetAsync();
            }
        }

        await Task.WhenAll(ProducerOneAsync(), ProducerTwoAsync(), ConsumerAsync());
    }

    private async Task RunDetailedExampleAsync()
    {
        async Task ThreadOneAsync()
        {
            await Task.Delay(10);
            AddEvent("Thread 1: Put 1.");
            Put(1);
            await Task.Delay(200);
            AddEvent("Thread 1: Put 4.");
            Put(4);
        }

        async Task ThreadTwoAsync()
        {
            await Task.Delay(20);
            AddEvent("Thread 2: Put 2.");
            Put(2);
            await Task.Delay(150);
            AddEvent("Thread 2: Put 3.");
            Put(3);
            await GetAsync();
        }

        async Task ThreadThreeAsync()
        {
            await Task.Delay(10);
            await Task.Delay(100);
            AddEvent("Thread 3: begin three Get calls.");
            await GetAsync();
            await GetAsync();
            await GetAsync();
        }

        await Task.WhenAll(ThreadOneAsync(), ThreadTwoAsync(), ThreadThreeAsync());
    }

    private void Put(int value)
    {
        var item = new PendingPut(++_putSequence, value);
        _puts.Add(item);
        AddEvent($"Put #{item.Id} queued value {value}.");
        StatusText.Text = $"Put {value} returned";
        _buffer!.Put(value);
        UpdateControls();
    }

    private async Task<int> GetAsync()
    {
        var item = new PendingGet(++_getSequence);
        _gets.Add(item);
        AddEvent($"Get #{item.Id} started and will block until a Put matches.");
        UpdateControls();

        var buffer = _buffer!;
        var value = await Task.Run(buffer.Get);
        AddEvent($"Get #{item.Id} returned {value}.");
        UpdateControls();
        return value;
    }

    private void ResetDemo()
    {
        if (_gets.Count > 0)
        {
            return;
        }

        _buffer = new VisualJoinAsyncBuffer();
        var currentBuffer = _buffer;
        currentBuffer.Matched += value =>
        {
            Dispatcher.BeginInvoke(() =>
            {
                if (ReferenceEquals(_buffer, currentBuffer))
                {
                    RecordMatch(value);
                }
            });
        };

        _puts.Clear();
        _gets.Clear();
        _matches.Clear();
        _events.Clear();
        _putSequence = 0;
        _getSequence = 0;
        StatusText.Text = "Ready";
        AddEvent($"{_exampleName} visualizer reset.");
        UpdateControls();
    }

    private void RecordMatch(int value)
    {
        var put = _puts.FirstOrDefault(item => item.Value == value);
        var get = _gets.FirstOrDefault();

        if (put is not null)
        {
            _puts.Remove(put);
        }

        if (get is not null)
        {
            _gets.Remove(get);
        }

        var description = $"Get #{get?.Id.ToString() ?? "?"} + Put #{put?.Id.ToString() ?? "?"} -> {value}";
        _matches.Add(description);
        AddEvent($"Chord matched: {description}");
        UpdateControls();
    }

    private void AddEvent(string message)
    {
        var entry = $"[{DateTime.Now:HH:mm:ss.fff}] {message}";
        _events.Add(entry);
        EventLogList.ScrollIntoView(entry);
    }

    private void UpdateControls()
    {
        PutCountText.Text = $"{_puts.Count} pending";
        GetCountText.Text = $"{_gets.Count} blocked";
        MatchCountText.Text = $"{_matches.Count} complete";
        PutButton.IsEnabled = !_isRunning;
        GetButton.IsEnabled = !_isRunning;
        RunButton.IsEnabled = !_isRunning && _gets.Count == 0;
        ResetButton.IsEnabled = !_isRunning && _gets.Count == 0;
    }

    public sealed class PendingPut
    {
        public PendingPut(int id, int value)
        {
            Id = id;
            Value = value;
        }

        public int Id { get; }

        public int Value { get; }

        public override string ToString()
        {
            return $"Put #{Id}: {Value}";
        }
    }

    public sealed class PendingGet
    {
        public PendingGet(int id)
        {
            Id = id;
        }

        public int Id { get; }

        public override string ToString()
        {
            return $"Get #{Id}: waiting";
        }
    }
}
