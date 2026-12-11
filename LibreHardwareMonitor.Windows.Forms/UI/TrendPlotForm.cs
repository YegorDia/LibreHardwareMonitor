using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Windows.Forms;
using LibreHardwareMonitor.Hardware;
using LibreHardwareMonitor.Windows.Forms.Utilities;
using OxyPlot;
using OxyPlot.Annotations;
using OxyPlot.Axes;
using OxyPlot.Series;
using OxyPlot.WindowsForms;

namespace LibreHardwareMonitor.Windows.Forms.UI;

public class TrendPlotForm : Form
{
    public TrendPlotForm(ISensor sensor, TrackerState state, UnitManager unitManager)
    {
        Text = "Trend — " + sensor.Hardware.Name + " " + sensor.Name;
        StartPosition = FormStartPosition.CenterParent;
        Size = new Size(880, 500);
        MinimumSize = new Size(560, 320);
        ShowInTaskbar = false;

        var days = new List<DateTime>();
        foreach (KeyValuePair<string, DailyAggregate> pair in state.Daily)
        {
            if (DateTime.TryParseExact(pair.Key, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime parsed))
                days.Add(parsed);
        }

        days.Sort();

        var avg = new List<DataPoint>();
        var min = new List<DataPoint>();
        var max = new List<DataPoint>();
        foreach (DateTime day in days)
        {
            string key = day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            if (!state.Daily.TryGetValue(key, out DailyAggregate agg))
                continue;

            double x = DateTimeAxis.ToDouble(day);
            avg.Add(new DataPoint(x, agg.Average));
            min.Add(new DataPoint(x, agg.Min));
            max.Add(new DataPoint(x, agg.Max));
        }

        if (avg.Count == 0)
        {
            Controls.Add(new Label
            {
                Dock = DockStyle.Fill,
                Text = "No daily data recorded yet for this sensor.",
                TextAlign = ContentAlignment.MiddleCenter
            });
            return;
        }

        var model = new PlotModel
        {
            IsLegendVisible = true,
            Background = OxyColors.White
        };

        model.Axes.Add(new DateTimeAxis
        {
            Position = AxisPosition.Bottom,
            Title = "Date",
            StringFormat = "M/dd",
            MajorGridlineStyle = LineStyle.Solid,
            MinorGridlineStyle = LineStyle.None
        });

        model.Axes.Add(new LinearAxis
        {
            Position = AxisPosition.Left,
            Title = sensor.SensorType.ToString(),
            Unit = UnitFor(sensor.SensorType, unitManager),
            MajorGridlineStyle = LineStyle.Solid,
            MinorGridlineStyle = LineStyle.None,
            MinimumPadding = 0.05,
            MaximumPadding = 0.05
        });

        var maxSeries = new LineSeries { Title = "Max", Color = OxyColors.Silver, StrokeThickness = 1, MarkerType = MarkerType.None };
        maxSeries.Points.AddRange(max);
        model.Series.Add(maxSeries);

        var minSeries = new LineSeries { Title = "Min", Color = OxyColors.Silver, StrokeThickness = 1, MarkerType = MarkerType.None };
        minSeries.Points.AddRange(min);
        model.Series.Add(minSeries);

        var avgSeries = new LineSeries
        {
            Title = "Daily average",
            Color = OxyColors.DodgerBlue,
            StrokeThickness = 2,
            MarkerType = MarkerType.Circle,
            MarkerSize = 5,
            MarkerFill = OxyColors.DodgerBlue
        };
        avgSeries.Points.AddRange(avg);
        model.Series.Add(avgSeries);

        if (state.Frozen != null)
        {
            double mean = state.Frozen.Mean;
            double threshold = mean * state.Config.MarginPercent / 100.0;
            if (state.Config.DeltaAbsolute.HasValue)
                threshold = Math.Max(threshold, state.Config.DeltaAbsolute.Value);

            model.Annotations.Add(NewHorizontalLine(mean, OxyColors.Gray, LineStyle.Dash, 1.5, "Baseline"));

            bool watchHigh = state.Config.Direction == AnomalyDirection.High || state.Config.Direction == AnomalyDirection.Both;
            bool watchLow = state.Config.Direction == AnomalyDirection.Low || state.Config.Direction == AnomalyDirection.Both;
            if (watchHigh)
                model.Annotations.Add(NewHorizontalLine(mean + threshold, OxyColors.OrangeRed, LineStyle.Dot, 1, "Threshold"));
            if (watchLow)
                model.Annotations.Add(NewHorizontalLine(mean - threshold, OxyColors.OrangeRed, LineStyle.Dot, 1, "Threshold"));
        }

        Controls.Add(new PlotView { Dock = DockStyle.Fill, Model = model });
    }

    private static LineAnnotation NewHorizontalLine(double y, OxyColor color, LineStyle style, double thickness, string text)
    {
        return new LineAnnotation
        {
            Type = LineAnnotationType.Horizontal,
            Y = y,
            Color = color,
            StrokeThickness = thickness,
            LineStyle = style,
            Text = text,
            BorderBackground = OxyColors.White,
            BorderStrokeThickness = 0,
            ClipByXAxis = true,
            ClipByYAxis = true
        };
    }

    private static string UnitFor(SensorType type, UnitManager unitManager)
    {
        switch (type)
        {
            case SensorType.Temperature:
                return unitManager.TemperatureUnit == TemperatureUnit.Fahrenheit ? "°F" : "°C";
            case SensorType.Voltage:
                return "V";
            case SensorType.Current:
                return "A";
            case SensorType.Clock:
                return "MHz";
            case SensorType.Load:
                return "%";
            case SensorType.Fan:
                return "RPM";
            case SensorType.Power:
                return "W";
            case SensorType.Flow:
                return "L/h";
            case SensorType.Level:
                return "%";
            case SensorType.Control:
                return "%";
            case SensorType.Data:
                return "GB";
            case SensorType.Frequency:
                return "Hz";
            case SensorType.Energy:
                return "mWh";
            default:
                return string.Empty;
        }
    }
}