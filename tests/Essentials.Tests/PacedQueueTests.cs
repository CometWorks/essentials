using System;
using System.Collections.Generic;
using System.Linq;
using Shared.Core;
using Xunit;

namespace Essentials.Tests;

/// <summary>The pacing of `!ess entities refresh`: a receiver that confirms at its own pace.</summary>
public sealed class PacedQueueTests
{
    private const int Limit = 500;
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(30);

    private readonly Dictionary<string, int> open = new();
    private readonly List<string> sent = new();
    private readonly List<string> givenUp = new();
    private DateTime now = new(2027, 1, 1);

    private PacedQueue<string> Queue(Dictionary<string, int> sizes) =>
        new(
            sizes.Keys,
            item => sizes[item],
            item => open[item],
            item =>
            {
                sent.Add(item);
                open[item] = sizes[item];
            },
            Limit,
            Patience,
            (item, left) => givenUp.Add($"{item} {left}")
        );

    private bool Update(PacedQueue<string> queue, double seconds = 1)
    {
        now += TimeSpan.FromSeconds(seconds);
        return queue.Update(now);
    }

    [Fact]
    public void Never_more_open_than_the_limit_and_everything_is_sent()
    {
        Dictionary<string, int> sizes = Enumerable
            .Range(0, 300)
            .ToDictionary(i => $"ship {i}", i => 1 + i % 40);
        PacedQueue<string> queue = Queue(sizes);
        int most = 0;
        for (int i = 0; !Update(queue); i++)
        {
            Assert.True(i < 1000, "never done");
            most = Math.Max(most, open.Values.Sum());
            int confirmed = 100;
            foreach (string item in sent)
            {
                int part = Math.Min(confirmed, open[item]);
                open[item] -= part;
                confirmed -= part;
            }
        }
        Assert.InRange(most, Limit / 2, Limit);
        Assert.Equal(sizes.Keys, sent);
        Assert.Equal(300, queue.Count);
    }

    [Fact]
    public void A_large_grid_is_sent_alone()
    {
        PacedQueue<string> queue = Queue(
            new()
            {
                ["ship"] = 10,
                ["base"] = 4000,
                ["next"] = 10,
            }
        );
        Update(queue);
        Assert.Equal(new[] { "ship" }, sent);
        open["ship"] = 0;
        Update(queue);
        Assert.Equal(new[] { "ship", "base" }, sent);
        open["base"] = 1;
        Assert.False(Update(queue));
        Assert.Equal(new[] { "ship", "base", "next" }, sent);
    }

    [Fact]
    public void What_is_gone_is_left_out()
    {
        PacedQueue<string> queue = Queue(new() { ["gone"] = 0, ["ship"] = 1 });
        Update(queue);
        open["ship"] = 0;
        Assert.True(Update(queue));
        Assert.Equal(new[] { "ship" }, sent);
    }

    [Fact]
    public void One_that_is_never_confirmed_holds_up_the_others_for_a_while_only()
    {
        PacedQueue<string> queue = Queue(new() { ["stuck"] = 600, ["ship"] = 1 });
        Update(queue);
        open["stuck"] = 500;
        Update(queue, 29);
        Update(queue, 29);
        Assert.Equal(new[] { "stuck" }, sent);
        Update(queue, 1);
        Assert.Equal(new[] { "stuck", "ship" }, sent);
        Assert.Equal(new[] { "stuck 500" }, givenUp);
    }
}
