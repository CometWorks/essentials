using System.Text;
using ServerPlugin.Features.Grids;
using Xunit;
using Answer = ServerPlugin.Features.Grids.ShipFixerCluster.Answer;

namespace Essentials.Tests;

/// <summary>What the caller hears when several cluster nodes answer a ship fixer request.</summary>
public class ShipFixerClusterTests
{
    private static readonly Answer NotFound = new() { Result = ShipFixerResult.GridNotFound };

    private static Answer Found(long gridId, ShipFixerResult result = ShipFixerResult.OK) =>
        new()
        {
            Result = result,
            GridId = gridId,
            GridName = "Miner",
        };

    [Fact]
    public void The_node_that_has_the_grid_speaks_for_it() =>
        Assert.Equal(7, ShipFixerCluster.Best(new[] { NotFound, Found(7), null })?.GridId);

    [Fact]
    public void The_same_name_on_two_nodes_is_ambiguous() =>
        Assert.Equal(
            ShipFixerResult.TooManyGrids,
            ShipFixerCluster.Best(new[] { Found(7), Found(8) })?.Result
        );

    [Fact]
    public void The_same_name_twice_on_one_node_wins_over_a_single_match_elsewhere() =>
        Assert.Equal(
            ShipFixerResult.TooManyGrids,
            ShipFixerCluster
                .Best(
                    new[]
                    {
                        Found(7),
                        new Answer { Result = ShipFixerResult.TooManyGrids },
                    }
                )
                ?.Result
        );

    [Fact]
    public void A_grid_on_its_way_between_two_nodes_is_one_grid() =>
        Assert.Equal(
            ShipFixerResult.OK,
            ShipFixerCluster.Best(new[] { Found(7, ShipFixerResult.GridMoving), Found(7) })?.Result
        );

    [Theory]
    [InlineData(ShipFixerResult.ShipFixed)]
    [InlineData(ShipFixerResult.ShipFixedMoved)]
    [InlineData(ShipFixerResult.ShipFixedStuck)]
    [InlineData(ShipFixerResult.ShipFixedLocked)]
    internal void The_node_that_fixed_the_grid_speaks_for_it(ShipFixerResult result)
    {
        Assert.True(result.IsFixed());
        Assert.Equal(result, ShipFixerCluster.Best(new[] { NotFound, Found(7, result) })?.Result);
    }

    [Fact]
    public void A_refusal_wins_over_nodes_without_the_grid() =>
        Assert.Equal(
            ShipFixerResult.Refused,
            ShipFixerCluster.Best(new[] { NotFound, Found(7, ShipFixerResult.Refused) })?.Result
        );

    [Fact]
    public void An_answer_survives_the_trip_with_line_breaks_in_its_texts()
    {
        Answer sent = Found(7, ShipFixerResult.Refused);
        sent.Refusal = "You can't fix a grid\noccupied by Bob.";
        sent.GridName = "Miner\nTwo";

        Answer received = Answer.Decode(sent.Encode());

        Assert.Equal(ShipFixerResult.Refused, received.Result);
        Assert.Equal(7, received.GridId);
        Assert.Equal("You can't fix a grid occupied by Bob.", received.Refusal);
        Assert.Equal("Miner\nTwo", received.GridName);
    }

    [Fact]
    public void A_payload_of_another_shape_is_no_answer() =>
        Assert.Null(Answer.Decode(Encoding.UTF8.GetBytes("OK\n7\nMiner")));
}
