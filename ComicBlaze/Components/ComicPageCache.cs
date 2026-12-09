using System;
using System.Collections.Generic;

namespace ComicBlaze.Components;

internal sealed class ComicPageCache
{
    private readonly long _byteLimit;
    private readonly Dictionary<string, LinkedListNode<CachedPage>> _pages = new(
        StringComparer.Ordinal
    );
    private readonly LinkedList<CachedPage> _leastRecentlyUsed = new();
    private long _cachedBytes;

    public ComicPageCache(long byteLimit)
    {
        _byteLimit = byteLimit;
    }

    public bool TryGet(string name, out byte[] bytes)
    {
        if (_pages.TryGetValue(name, out var node))
        {
            _leastRecentlyUsed.Remove(node);
            _leastRecentlyUsed.AddFirst(node);
            bytes = node.Value.Bytes;
            return true;
        }

        bytes = default!;
        return false;
    }

    public void Add(string name, byte[] bytes)
    {
        if (_byteLimit == 0 || bytes.LongLength > _byteLimit)
        {
            return;
        }

        if (_pages.Remove(name, out var existingNode))
        {
            _leastRecentlyUsed.Remove(existingNode);
            _cachedBytes -= existingNode.Value.Bytes.LongLength;
        }

        var node = _leastRecentlyUsed.AddFirst(new CachedPage(name, bytes));
        _pages.Add(name, node);
        _cachedBytes += bytes.LongLength;

        while (_cachedBytes > _byteLimit && _leastRecentlyUsed.Last is { } oldest)
        {
            _leastRecentlyUsed.RemoveLast();
            _pages.Remove(oldest.Value.Name);
            _cachedBytes -= oldest.Value.Bytes.LongLength;
        }
    }

    public void Clear()
    {
        _pages.Clear();
        _leastRecentlyUsed.Clear();
        _cachedBytes = 0;
    }

    private sealed record CachedPage(string Name, byte[] Bytes);
}
