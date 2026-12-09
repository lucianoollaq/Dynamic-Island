using System;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace DynamicIsland;

public partial class MonthCalendar : UserControl
{
    private static readonly CultureInfo Spanish = CultureInfo.GetCultureInfo("es-AR");
    private DateOnly _today = DateOnly.FromDateTime(DateTime.Today);
    private DateOnly _month;

    public MonthCalendar()
    {
        InitializeComponent();
        _month = FirstOfMonth(_today);
        ShowMonth();
    }

    internal void RefreshToday()
    {
        var today = DateOnly.FromDateTime(DateTime.Today);
        if (today == _today)
            return;

        if (_month == FirstOfMonth(_today))
            _month = FirstOfMonth(today);

        _today = today;
        ShowMonth();
    }

    private static DateOnly FirstOfMonth(DateOnly date) => new(date.Year, date.Month, 1);

    private void OnToday(object sender, RoutedEventArgs e)
    {
        _today = DateOnly.FromDateTime(DateTime.Today);
        var month = FirstOfMonth(_today);
        int direction = month.CompareTo(_month);
        _month = month;
        ShowMonth(direction);
    }

    private void OnPreviousMonth(object sender, RoutedEventArgs e)
    {
        _month = _month.AddMonths(-1);
        ShowMonth(-1);
    }

    private void OnNextMonth(object sender, RoutedEventArgs e)
    {
        _month = _month.AddMonths(1);
        ShowMonth(1);
    }

    private void ShowMonth(int direction = 0)
    {
        string title = _month.ToString("MMMM yyyy", Spanish);
        MonthTitle.Text = Spanish.TextInfo.ToTitleCase(title);
        TodayButton.Visibility = _month != FirstOfMonth(_today) ? Visibility.Visible : Visibility.Collapsed;
        PreviousMonthButton.IsEnabled = _month != DateOnly.MinValue;
        NextMonthButton.IsEnabled = _month != FirstOfMonth(DateOnly.MaxValue);

        int weekdayOffset = (_month.DayOfWeek - DayOfWeek.Monday + 7) % 7;
        int firstDay = _month.DayNumber - weekdayOffset;
        var days = new CalendarDay?[42];
        for (int index = 0; index < days.Length; index++)
        {
            int dayNumber = firstDay + index;
            if (dayNumber < DateOnly.MinValue.DayNumber || dayNumber > DateOnly.MaxValue.DayNumber)
                continue;

            var date = DateOnly.FromDayNumber(dayNumber);
            if (date.Month != _month.Month)
                continue;

            bool isToday = date == _today;
            string label = date.ToString("D", Spanish);
            days[index] = new CalendarDay(date.Day, isToday ? $"{label} (hoy)" : label, isToday);
        }

        CalendarDays.ItemsSource = days;
        if (direction != 0 && IsVisible && CalendarDays.ActualWidth > 0)
            RevealDays(direction);
    }

    private void RevealDays(int direction)
    {
        double width = CalendarDays.ActualWidth;
        double height = CalendarDays.ActualHeight;
        var start = new Rect(direction > 0 ? width : 0, 0, 0, height);
        var reveal = new RectangleGeometry(start);
        CalendarDays.Clip = reveal;

        var animation = new RectAnimation(start, new Rect(0, 0, width, height), TimeSpan.FromMilliseconds(180))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };
        animation.Completed += (_, _) =>
        {
            if (ReferenceEquals(CalendarDays.Clip, reveal))
                CalendarDays.Clip = null;
        };
        reveal.BeginAnimation(RectangleGeometry.RectProperty, animation);
    }

    private sealed record CalendarDay(int Number, string Label, bool IsToday);
}
