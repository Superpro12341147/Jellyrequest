using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace Jellyfin.Plugin.AccountRequests.Storage;

/// <summary>
/// One submitted request.
/// </summary>
public sealed class AccountRequest
{
    public Guid Id { get; set; }
    public string Username { get; set; } = string.Empty;
    public string PasswordCipher { get; set; } = string.Empty;
    public string? Note { get; set; }
    public string Status { get; set; } = "Pending";
    public DateTime CreatedUtc { get; set; }
    public DateTime? DecidedUtc { get; set; }
    public string? DecidedBy { get; set; }
    public string? RejectReason { get; set; }
    public string? CreatedIp { get; set; }
    public string? UserAgent { get; set; }
    public string? ApprovedUserId { get; set; }
    public string? Error { get; set; }
}

internal sealed class StoreData
{
    public List<AccountRequest> Requests { get; set; } = new();
}

/// <summary>
/// Thread-safe JSON-backed store for requests.
/// </summary>
public sealed class RequestStore
{
    private static readonly object InstanceLock = new();
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private static RequestStore? _instance;
    private readonly object _sync = new();
    private readonly string _path;
    private StoreData _data;

    private RequestStore(string folder)
    {
        Directory.CreateDirectory(folder);
        _path = Path.Combine(folder, "requests.json");
        _data = Load();
    }

    /// <summary>Gets the singleton store for a data folder.</summary>
    public static RequestStore Get(string folder)
    {
        if (_instance is not null)
        {
            return _instance;
        }

        lock (InstanceLock)
        {
            return _instance ??= new RequestStore(folder);
        }
    }

    /// <summary>Adds a new pending request.</summary>
    public AccountRequest Add(string username, string passwordCipher, string? note, string? ip, string? userAgent)
    {
        lock (_sync)
        {
            var request = new AccountRequest
            {
                Id = Guid.NewGuid(),
                Username = username,
                PasswordCipher = passwordCipher,
                Note = note,
                Status = "Pending",
                CreatedUtc = DateTime.UtcNow,
                CreatedIp = ip,
                UserAgent = userAgent
            };
            _data.Requests.Add(request);
            Save();
            return Clone(request);
        }
    }

    /// <summary>Gets one request by id.</summary>
    public AccountRequest? Get(Guid id)
    {
        lock (_sync)
        {
            var request = _data.Requests.FirstOrDefault(r => r.Id == id);
            return request is null ? null : Clone(request);
        }
    }

    /// <summary>Gets all requests, newest first.</summary>
    public List<AccountRequest> All()
    {
        lock (_sync)
        {
            return _data.Requests
                .OrderByDescending(r => r.CreatedUtc)
                .Select(Clone)
                .ToList();
        }
    }

    /// <summary>Counts requests that are still pending.</summary>
    public int CountPending()
    {
        lock (_sync)
        {
            return _data.Requests.Count(r => string.Equals(r.Status, "Pending", StringComparison.OrdinalIgnoreCase));
        }
    }

    /// <summary>Checks for an existing pending request with this username.</summary>
    public bool HasPendingUsername(string username)
    {
        lock (_sync)
        {
            return _data.Requests.Any(r =>
                string.Equals(r.Status, "Pending", StringComparison.OrdinalIgnoreCase)
                && string.Equals(r.Username, username, StringComparison.OrdinalIgnoreCase));
        }
    }

    /// <summary>Applies a change to a request and persists it.</summary>
    public bool Mutate(Guid id, Action<AccountRequest> action)
    {
        lock (_sync)
        {
            var request = _data.Requests.FirstOrDefault(r => r.Id == id);
            if (request is null)
            {
                return false;
            }

            action(request);
            Save();
            return true;
        }
    }

    /// <summary>Deletes a request record.</summary>
    public bool Remove(Guid id)
    {
        lock (_sync)
        {
            var request = _data.Requests.FirstOrDefault(r => r.Id == id);
            if (request is null)
            {
                return false;
            }

            _data.Requests.Remove(request);
            Save();
            return true;
        }
    }

    /// <summary>Deletes handled requests that were decided before the cutoff.</summary>
    public int PurgeDecided(DateTime cutoffUtc)
    {
        lock (_sync)
        {
            var removed = _data.Requests.RemoveAll(r =>
                !string.Equals(r.Status, "Pending", StringComparison.OrdinalIgnoreCase)
                && (r.DecidedUtc ?? r.CreatedUtc) < cutoffUtc);

            if (removed > 0)
            {
                Save();
            }

            return removed;
        }
    }

    private StoreData Load()
    {
        if (!File.Exists(_path))
        {
            return new StoreData();
        }

        try
        {
            var json = File.ReadAllText(_path);
            return JsonSerializer.Deserialize<StoreData>(json, JsonOptions) ?? new StoreData();
        }
        catch
        {
            try
            {
                File.Copy(_path, _path + ".corrupt-" + DateTime.UtcNow.ToString("yyyyMMddHHmmss"), true);
            }
            catch
            {
                // Ignore backup failures.
            }

            return new StoreData();
        }
    }

    private void Save()
    {
        var tmp = _path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(_data, JsonOptions));
        SecretBox.RestrictPermissions(tmp);
        File.Move(tmp, _path, true);
    }

    private static AccountRequest Clone(AccountRequest r)
    {
        return new AccountRequest
        {
            Id = r.Id,
            Username = r.Username,
            PasswordCipher = r.PasswordCipher,
            Note = r.Note,
            Status = r.Status,
            CreatedUtc = r.CreatedUtc,
            DecidedUtc = r.DecidedUtc,
            DecidedBy = r.DecidedBy,
            RejectReason = r.RejectReason,
            CreatedIp = r.CreatedIp,
            UserAgent = r.UserAgent,
            ApprovedUserId = r.ApprovedUserId,
            Error = r.Error
        };
    }
}
