using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Text.Json;

namespace LibreHardwareMonitor.Windows.Forms.Utilities;

public class SensorTrackersStore
{
    private const string FileName = "SensorTrackers.dat";

    private readonly string _filePath;

    private static readonly JsonSerializerOptions SerializerOptions = new JsonSerializerOptions
    {
        IncludeFields = true,
        WriteIndented = false
    };

    public SensorTrackersStore(string filePath = null)
    {
        _filePath = filePath ?? Path.Combine(AppDomain.CurrentDomain.BaseDirectory, FileName);
    }

    public Dictionary<string, TrackerState> Load()
    {
        try
        {
            if (!File.Exists(_filePath))
                return new Dictionary<string, TrackerState>();

            byte[] compressed = File.ReadAllBytes(_filePath);
            using (var input = new MemoryStream(compressed))
            using (var gzip = new GZipStream(input, CompressionMode.Decompress))
            using (var reader = new StreamReader(gzip, Encoding.UTF8))
            {
                string json = reader.ReadToEnd();
                Dictionary<string, TrackerState> result =
                    JsonSerializer.Deserialize<Dictionary<string, TrackerState>>(json, SerializerOptions);

                return result ?? new Dictionary<string, TrackerState>();
            }
        }
        catch
        {
            return new Dictionary<string, TrackerState>();
        }
    }

    public void Save(Dictionary<string, TrackerState> trackers)
    {
        try
        {
            string json = JsonSerializer.Serialize(trackers, SerializerOptions);
            byte[] bytes = Encoding.UTF8.GetBytes(json);

            using (var output = new MemoryStream())
            {
                using (var gzip = new GZipStream(output, CompressionMode.Compress))
                    gzip.Write(bytes, 0, bytes.Length);

                File.WriteAllBytes(_filePath, output.ToArray());
            }
        }
        catch
        {
        }
    }
}