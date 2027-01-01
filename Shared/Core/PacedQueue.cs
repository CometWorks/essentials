using System;
using System.Collections.Generic;
using System.Linq;

namespace Shared.Core;

/// <summary>
/// Sends items in portions the receiver keeps up with: the next one goes out once enough of the earlier
/// ones is confirmed.
/// </summary>
internal sealed class PacedQueue<T>
{
    private sealed class Sent
    {
        public T Item;
        public int Open;
        public DateTime Moved;
    }

    private readonly Queue<T> waiting;
    private readonly List<Sent> sent = new List<Sent>();
    private readonly Func<T, int> size;
    private readonly Func<T, int> open;
    private readonly Action<T> send;
    private readonly Action<T, int> giveUp;
    private readonly int limit;
    private readonly TimeSpan patience;

    /// <param name="items">What to send, in this order.</param>
    /// <param name="size">How many confirmations an item takes, 0 to leave it out.</param>
    /// <param name="open">How many confirmations of a sent item are missing.</param>
    /// <param name="send">Sends an item.</param>
    /// <param name="limit">Most missing confirmations at a time. An item above it is sent alone.</param>
    /// <param name="patience">An item without a confirmation for this long holds up the others no more.</param>
    /// <param name="giveUp">Told such an item and how many confirmations it misses.</param>
    public PacedQueue(
        IEnumerable<T> items,
        Func<T, int> size,
        Func<T, int> open,
        Action<T> send,
        int limit,
        TimeSpan patience,
        Action<T, int> giveUp
    )
    {
        waiting = new Queue<T>(items);
        this.size = size;
        this.open = open;
        this.send = send;
        this.limit = limit;
        this.patience = patience;
        this.giveUp = giveUp;
    }

    /// <summary>Items sent so far.</summary>
    public int Count { get; private set; }

    /// <summary>Sends what fits now. Returns true once everything is sent and confirmed.</summary>
    public bool Update(DateTime now)
    {
        foreach (Sent one in sent)
        {
            int left = open(one.Item);
            if (left != one.Open)
                one.Moved = now;
            one.Open = left;
            if (left > 0 && now - one.Moved >= patience)
            {
                giveUp(one.Item, left);
                one.Open = 0;
            }
        }
        sent.RemoveAll(one => one.Open == 0);

        int total = sent.Sum(one => one.Open);
        while (waiting.Count > 0)
        {
            int next = size(waiting.Peek());
            if (next > 0 && total > 0 && total + next > limit)
                return false;

            T item = waiting.Dequeue();
            if (next <= 0)
                continue;
            send(item);
            Count++;
            total += next;
            sent.Add(
                new Sent
                {
                    Item = item,
                    Open = next,
                    Moved = now,
                }
            );
        }
        return sent.Count == 0;
    }
}
