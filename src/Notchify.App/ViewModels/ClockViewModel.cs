using System.Globalization;
using Notchify.App.Mvvm;

namespace Notchify.App.ViewModels;

public sealed class ClockViewModel : ObservableObject
{
    private string _time = string.Empty;
    private string _weekday = string.Empty;
    private string _date = string.Empty;

    public string Time { get => _time; private set => Set(ref _time, value); }
    public string Weekday { get => _weekday; private set => Set(ref _weekday, value); }
    public string Date { get => _date; private set => Set(ref _date, value); }

    public void Update()
    {
        var now = DateTime.Now;
        var culture = CultureInfo.CurrentCulture;
        Time = now.ToString("t", culture);
        var weekday = now.ToString("dddd", culture);
        Weekday = weekday.Length > 0 ? char.ToUpper(weekday[0], culture) + weekday[1..] : weekday;
        Date = now.ToString("D", culture).Replace(now.ToString("dddd", culture) + ", ", string.Empty, StringComparison.OrdinalIgnoreCase);
    }
}
