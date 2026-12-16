using System;
using System.Windows;
using System.Windows.Threading;
using UpsDeck.Models;

namespace UpsDeck.UI;

public partial class CriticalCountdownWindow : Window
{
    private readonly DispatcherTimer _timer;
    private int _secondsLeft;

    public bool ActionConfirmed { get; private set; }
    public bool Snoozed { get; private set; }

    public CriticalCountdownWindow(CriticalActionType action, int countdownSeconds, int currentPercent)
    {
        InitializeComponent();
        _secondsLeft = Math.Max(5, countdownSeconds);

        string actionName = action switch
        {
            CriticalActionType.Hibernate => "гібернацію",
            CriticalActionType.Sleep => "режим сну",
            CriticalActionType.Shutdown => "вимкнення",
            _ => "захист"
        };
        ActionSubtitle.Text = $"ПК перейде в {actionName} для збереження вашої роботи";
        ChargeInfoText.Text = $"Поточний заряд: {currentPercent}% • Живлення від батареї";
        CountdownText.Text = $"{_secondsLeft} сек";

        _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _timer.Tick += (_, _) =>
        {
            _secondsLeft--;
            CountdownText.Text = $"{_secondsLeft} сек";
            if (_secondsLeft <= 0)
            {
                _timer.Stop();
                ActionConfirmed = true;
                Close();
            }
        };
        Loaded += (_, _) => _timer.Start();
        Closed += (_, _) => _timer.Stop();
    }

    public void CancelDueToGridRestored()
    {
        _timer.Stop();
        ActionConfirmed = false;
        Close();
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        ActionConfirmed = false;
        Snoozed = false;
        Close();
    }

    private void Snooze_Click(object sender, RoutedEventArgs e)
    {
        ActionConfirmed = false;
        Snoozed = true;
        Close();
    }

    private void ExecuteNow_Click(object sender, RoutedEventArgs e)
    {
        ActionConfirmed = true;
        Close();
    }
}
