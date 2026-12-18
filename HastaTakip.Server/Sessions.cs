using System.Collections.Concurrent;
using System.Security.Cryptography;
using HastaTakip.Core;

namespace HastaTakip.Server;

/// <summary>Giriş yapmış bir kullanıcı: kendi veritabanı bağlantısı ve sırası vardır.</summary>
public sealed class Session(HealthService service) : IDisposable
{
    public HealthService Service { get; } = service;
    public SemaphoreSlim Turn { get; } = new(1);
    public DateTime LastUsed { get; set; } = DateTime.UtcNow;

    public void Dispose() => Service.Dispose();
}

public sealed class Sessions : IDisposable
{
    private static readonly TimeSpan IdleLimit = TimeSpan.FromHours(10);
    private readonly ConcurrentDictionary<string, Session> _sessions = new();

    public string Add(HealthService service)
    {
        var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        _sessions[token] = new Session(service);
        return token;
    }

    public Session? Find(string token) => _sessions.GetValueOrDefault(token);

    /// <summary>Çağıran, oturumun sırasını elinde tutmalı.</summary>
    public void Remove(string token)
    {
        if (_sessions.TryRemove(token, out var session)) session.Dispose();
    }

    public void RemoveIdle()
    {
        foreach (var (token, session) in _sessions.Where(x => DateTime.UtcNow - x.Value.LastUsed > IdleLimit))
        {
            if (!session.Turn.Wait(0)) continue; // şu an kullanılıyor
            Remove(token);
            session.Turn.Release();
        }
    }

    public void Dispose()
    {
        foreach (var token in _sessions.Keys) Remove(token);
    }
}
