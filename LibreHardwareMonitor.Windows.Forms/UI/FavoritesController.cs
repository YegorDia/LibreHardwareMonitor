using System;
using System.Collections.Generic;
using LibreHardwareMonitor.Hardware;
using LibreHardwareMonitor.Windows.Forms.Utilities;

namespace LibreHardwareMonitor.Windows.Forms.UI;

public class FavoritesController
{
    private readonly FavoritesNode _favoritesNode;
    private readonly IComputer _computer;
    private readonly PersistentSettings _settings;
    private readonly UnitManager _unitManager;
    private readonly SensorStatsService _statsService;
    private readonly EventHandler _plotSelectionChanged;
    private readonly Dictionary<string, SensorNode> _proxies = new Dictionary<string, SensorNode>();
    private readonly Dictionary<string, Node> _hardwareGroups = new Dictionary<string, Node>();

    public FavoritesController(FavoritesNode favoritesNode, IComputer computer, PersistentSettings settings, UnitManager unitManager, SensorStatsService statsService, EventHandler plotSelectionChanged)
    {
        _favoritesNode = favoritesNode;
        _computer = computer;
        _settings = settings;
        _unitManager = unitManager;
        _statsService = statsService;
        _plotSelectionChanged = plotSelectionChanged;

        _computer.HardwareAdded += HardwareAdded;
        _computer.HardwareRemoved += HardwareRemoved;

        foreach (IHardware hardware in _computer.Hardware)
            HardwareAdded(hardware);

        UpdateFavoritesVisibility();
    }

    private void UpdateFavoritesVisibility()
    {
        _favoritesNode.IsVisible = _proxies.Count > 0;
    }

    private void HardwareAdded(IHardware hardware)
    {
        foreach (ISensor sensor in hardware.Sensors)
            SensorAdded(sensor);

        hardware.SensorAdded += SensorAdded;
        hardware.SensorRemoved += SensorRemoved;

        foreach (IHardware subHardware in hardware.SubHardware)
            HardwareAdded(subHardware);
    }

    private void HardwareRemoved(IHardware hardware)
    {
        hardware.SensorAdded -= SensorAdded;
        hardware.SensorRemoved -= SensorRemoved;

        foreach (ISensor sensor in hardware.Sensors)
            RemoveProxy(sensor);

        foreach (IHardware subHardware in hardware.SubHardware)
            HardwareRemoved(subHardware);
    }

    private void SensorAdded(ISensor sensor)
    {
        if (IsFavorite(sensor))
            AddProxy(sensor);
    }

    private void SensorRemoved(ISensor sensor)
    {
        RemoveProxy(sensor);
    }

    public bool IsFavorite(ISensor sensor)
    {
        return _settings.GetValue(new Identifier(sensor.Identifier, "favorite").ToString(), false);
    }

    public void SetFavorite(ISensor sensor, bool favorite)
    {
        _settings.SetValue(new Identifier(sensor.Identifier, "favorite").ToString(), favorite);

        if (favorite)
            AddProxy(sensor);
        else
            RemoveProxy(sensor);
    }

    private void AddProxy(ISensor sensor)
    {
        string key = sensor.Identifier.ToString();
        if (_proxies.ContainsKey(key))
            return;

        SensorNode proxy = new SensorNode(sensor, _settings, _unitManager, _statsService)
        {
            IsMirror = true
        };

        proxy.PlotSelectionChanged += _plotSelectionChanged;

        _proxies[key] = proxy;

        Node group = GetOrCreateHardwareGroup(sensor.Hardware);

        int i = 0;
        while (i < group.Nodes.Count && Compare((SensorNode)group.Nodes[i], proxy) < 0)
            i++;

        group.Nodes.Insert(i, proxy);
        UpdateFavoritesVisibility();
    }

    private Node GetOrCreateHardwareGroup(IHardware hardware)
    {
        string hardwareKey = hardware.Identifier.ToString();
        if (_hardwareGroups.TryGetValue(hardwareKey, out Node group))
            return group;

        group = new Node(hardware.Name)
        {
            Image = HardwareTypeImage.Instance.GetImage(hardware.HardwareType)
        };
        _hardwareGroups[hardwareKey] = group;

        int i = 0;
        while (i < _favoritesNode.Nodes.Count && string.Compare(_favoritesNode.Nodes[i].Text, group.Text, StringComparison.OrdinalIgnoreCase) < 0)
            i++;

        _favoritesNode.Nodes.Insert(i, group);
        return group;
    }

    private void RemoveProxy(ISensor sensor)
    {
        string key = sensor.Identifier.ToString();
        if (_proxies.TryGetValue(key, out SensorNode proxy))
        {
            Node group = proxy.Parent;
            group?.Nodes.Remove(proxy);
            proxy.PlotSelectionChanged -= _plotSelectionChanged;
            _proxies.Remove(key);

            if (group != null && group.Nodes.Count == 0)
            {
                _favoritesNode.Nodes.Remove(group);
                RemoveHardwareGroupKey(group);
            }

            UpdateFavoritesVisibility();
        }
    }

    private void RemoveHardwareGroupKey(Node group)
    {
        string keyToRemove = null;
        foreach (KeyValuePair<string, Node> pair in _hardwareGroups)
        {
            if (pair.Value == group)
            {
                keyToRemove = pair.Key;
                break;
            }
        }

        if (keyToRemove != null)
            _hardwareGroups.Remove(keyToRemove);
    }

    private static int Compare(SensorNode a, SensorNode b)
    {
        if (a.Sensor.SensorType != b.Sensor.SensorType)
            return a.Sensor.SensorType.CompareTo(b.Sensor.SensorType);

        return a.Sensor.Index.CompareTo(b.Sensor.Index);
    }
}