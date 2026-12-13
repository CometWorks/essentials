using System.Globalization;
using ServerPlugin.Features.Grids;
using Xunit;

namespace Essentials.Tests;

/// <summary>
/// The words typed after "admin voxels reset gps": a position in one of three forms, then a
/// radius. The parser takes plain text, so it runs without a game.
/// </summary>
public sealed class VoxelResetArgumentsTests
{
    private static void AssertParsed(
        string[] args,
        double x,
        double y,
        double z,
        double radius
    )
    {
        Assert.True(
            VoxelResetArguments.TryParse(
                args,
                out double px,
                out double py,
                out double pz,
                out double pr,
                out string error
            ),
            error
        );
        Assert.Null(error);
        Assert.Equal(x, px);
        Assert.Equal(y, py);
        Assert.Equal(z, pz);
        Assert.Equal(radius, pr);
    }

    [Fact]
    public void Three_separate_numbers_then_the_radius_read()
    {
        AssertParsed(new[] { "100", "200", "300", "50" }, 100, 200, 300, 50);
    }

    [Fact]
    public void Colon_separated_position_reads()
    {
        AssertParsed(new[] { "100:200:300", "50" }, 100, 200, 300, 50);
    }

    [Fact]
    public void Comma_separated_position_reads()
    {
        AssertParsed(new[] { "1,2,3", "5" }, 1, 2, 3, 5);
    }

    [Fact]
    public void Pasted_gps_string_reads()
    {
        AssertParsed(new[] { "GPS:Asteroid:1234.5:-678.25:90:#FF75C9F1:", "250" }, 1234.5, -678.25, 90, 250);
    }

    [Fact]
    public void Gps_prefix_is_matched_without_regard_to_case()
    {
        AssertParsed(new[] { "gps:Mine:1:2:3:", "10" }, 1, 2, 3, 10);
    }

    [Fact]
    public void Gps_name_with_spaces_is_split_into_words_and_still_reads()
    {
        // The command receives the words one by one, so a name with spaces arrives in pieces
        AssertParsed(new[] { "GPS:My", "Big", "Rock:1:2:3:#FFFFFF:", "75" }, 1, 2, 3, 75);
    }

    [Fact]
    public void Negative_and_decimal_numbers_read()
    {
        AssertParsed(new[] { "-1.5", "-20", "0.25", "12.5" }, -1.5, -20, 0.25, 12.5);
    }

    [Fact]
    public void Exponent_notation_reads()
    {
        AssertParsed(new[] { "1e3", "-2E2", "3", "1" }, 1000, -200, 3, 1);
    }

    [Fact]
    public void A_decimal_point_is_a_point_under_any_culture()
    {
        CultureInfo before = CultureInfo.CurrentCulture;
        try
        {
            // German uses a comma as the decimal separator
            CultureInfo.CurrentCulture = new CultureInfo("de-DE");
            AssertParsed(new[] { "1.5", "2.5", "3.5", "4.5" }, 1.5, 2.5, 3.5, 4.5);
        }
        finally
        {
            CultureInfo.CurrentCulture = before;
        }
    }

    [Fact]
    public void Position_is_a_whole_number_of_three_values()
    {
        Assert.False(VoxelResetArguments.TryParsePosition("1 2", out _, out _, out _));
        Assert.False(VoxelResetArguments.TryParsePosition("1 2 3 4", out _, out _, out _));
        Assert.False(VoxelResetArguments.TryParsePosition("GPS:Name:1:2", out _, out _, out _));
        Assert.False(VoxelResetArguments.TryParsePosition("", out _, out _, out _));
        Assert.False(VoxelResetArguments.TryParsePosition(null!, out _, out _, out _));
    }

    [Theory]
    [InlineData("a b c")]
    [InlineData("1 two 3")]
    [InlineData("GPS:Name:x:2:3:")]
    [InlineData("NaN 1 2")]
    [InlineData("Infinity 1 2")]
    [InlineData("1:2:3x")]
    public void Text_that_is_not_numbers_does_not_read(string text)
    {
        Assert.False(VoxelResetArguments.TryParsePosition(text, out _, out _, out _));
    }

    [Fact]
    public void Failed_position_leaves_zeroes()
    {
        Assert.False(VoxelResetArguments.TryParsePosition("1 2 bad", out double x, out double y, out double z));
        Assert.Equal(0, x);
        Assert.Equal(0, y);
        Assert.Equal(0, z);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("-5")]
    [InlineData("abc")]
    [InlineData("NaN")]
    [InlineData("Infinity")]
    public void Radius_must_be_a_positive_finite_number(string radius)
    {
        Assert.False(
            VoxelResetArguments.TryParse(
                new[] { "1", "2", "3", radius },
                out _,
                out _,
                out _,
                out double parsedRadius,
                out string error
            )
        );
        Assert.Equal("Radius must be greater than 0.", error);
        Assert.Equal(0, parsedRadius);
    }

    [Theory]
    [InlineData("1000.5")]
    [InlineData("5000")]
    [InlineData("1e300")]
    public void Radius_above_one_thousand_metres_points_to_the_planet_reset(string radius)
    {
        Assert.False(
            VoxelResetArguments.TryParse(
                new[] { "1", "2", "3", radius },
                out _,
                out _,
                out _,
                out double parsedRadius,
                out string error
            )
        );
        Assert.Equal(
            "The radius can be at most 1000 m. To reset a whole planet use !ess admin voxels reset planet <name>.",
            error
        );
        Assert.Equal(0, parsedRadius);
    }

    [Fact]
    public void Radius_of_exactly_one_thousand_metres_reads()
    {
        AssertParsed(new[] { "1", "2", "3", "1000" }, 1, 2, 3, 1000);
    }

    [Theory]
    [InlineData(0.5, null)]
    [InlineData(1000, null)]
    [InlineData(1000.5, "The radius can be at most 1000 m. To reset a whole planet use !ess admin voxels reset planet <name>.")]
    [InlineData(0, "Radius must be greater than 0.")]
    [InlineData(-1, "Radius must be greater than 0.")]
    [InlineData(double.NaN, "Radius must be greater than 0.")]
    [InlineData(double.PositiveInfinity, "Radius must be greater than 0.")]
    public void Radius_error_covers_every_radius_of_the_area_commands(double radius, string? expected)
    {
        Assert.Equal(expected, VoxelResetArguments.RadiusError(radius));
    }

    [Theory]
    [InlineData(1, null)]
    [InlineData(1000, null)]
    [InlineData(0, "Invalid distance! Give a distance in metres above 0.")]
    [InlineData(-5, "Invalid distance! Give a distance in metres above 0.")]
    [InlineData(double.NaN, "Invalid distance! Give a distance in metres above 0.")]
    [InlineData(double.PositiveInfinity, "Invalid distance! Give a distance in metres above 0.")]
    public void Cleanup_distance_must_be_above_zero_and_finite(double distance, string? expected)
    {
        Assert.Equal(expected, VoxelResetArguments.DistanceError(distance));
    }

    [Fact]
    public void Bad_coordinates_give_the_usage_line()
    {
        Assert.False(
            VoxelResetArguments.TryParse(
                new[] { "1", "oops", "3", "10" },
                out _,
                out _,
                out _,
                out _,
                out string error
            )
        );
        Assert.StartsWith("Invalid coordinates!", error);
        Assert.Contains(VoxelResetArguments.Usage, error);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void Too_few_words_give_the_usage_line(int count)
    {
        string[] args = count == 0 ? new string[0] : new[] { "10" };
        Assert.False(
            VoxelResetArguments.TryParse(args, out _, out _, out _, out _, out string error)
        );
        Assert.Equal(VoxelResetArguments.Usage, error);
    }

    [Fact]
    public void Missing_arguments_give_the_usage_line()
    {
        Assert.False(
            VoxelResetArguments.TryParse(null!, out _, out _, out _, out _, out string error)
        );
        Assert.Equal(VoxelResetArguments.Usage, error);
    }

    [Fact]
    public void Position_alone_without_a_radius_does_not_read_as_a_position_and_a_radius()
    {
        // "1 2 3" is three words: the last is taken as the radius and "1 2" is too short
        Assert.False(
            VoxelResetArguments.TryParse(
                new[] { "1", "2", "3" },
                out _,
                out _,
                out _,
                out _,
                out string error
            )
        );
        Assert.StartsWith("Invalid coordinates!", error);
    }
}
