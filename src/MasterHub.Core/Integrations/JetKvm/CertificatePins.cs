using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Security;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;

namespace MasterHub.Core.Integrations.JetKvm;

/// <summary>
/// Trust on first use for devices with a self-signed certificate: the first certificate seen at an address is remembered,
/// and from then on only that one is accepted there. A certificate Windows itself trusts is always accepted.
/// </summary>
public sealed class CertificatePins
{
    private readonly string _file;
    private readonly object _lock = new();

    public CertificatePins(string? file = null)
    {
        _file = file ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "MasterHub", "jetkvm-certificates.json");
    }

    /// <param name="address">Host and port the certificate was presented at.</param>
    public bool Accept(string address, X509Certificate? certificate, SslPolicyErrors errors)
    {
        if (errors == SslPolicyErrors.None) return true;
        if (certificate == null) return false;
        string fingerprint = Convert.ToHexString(SHA256.HashData(certificate.GetRawCertData()));
        lock (_lock)
        {
            var pins = Load();
            if (pins.TryGetValue(address.ToLowerInvariant(), out var known)) return known == fingerprint;
            pins[address.ToLowerInvariant()] = fingerprint;
            Save(pins);
            return true;
        }
    }

    public void Forget()
    {
        lock (_lock) Save(new Dictionary<string, string>());
    }

    private Dictionary<string, string> Load()
    {
        try
        {
            if (File.Exists(_file))
                return JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(_file)) ?? new();
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            Diagnostics.AppLog.Write($"[JetKVM] remembered certificates could not be read: {ex.Message}");
        }
        return new();
    }

    private void Save(Dictionary<string, string> pins)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_file)!);
            File.WriteAllText(_file, JsonSerializer.Serialize(pins));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Diagnostics.AppLog.Write($"[JetKVM] certificate not remembered: {ex.Message}");
        }
    }
}
