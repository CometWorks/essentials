using System.Globalization;
using System.Threading;
using ServerPlugin.Features.Support;
using Xunit;

namespace Essentials.Tests;

public sealed class CoordinateTextTests
{
    [Theory]
    [InlineData(19999.999999973177, "20000")]
    [InlineData(0.04568810341919516, "0.0456")]
    [InlineData(98.63016662435712, "98.6301")]
    [InlineData(-60.00068557204577, "-60.0006")]
    [InlineData(1.5233327758323867E-05, "0")]
    [InlineData(-0.0006855720457679126, "-0.0006")]
    [InlineData(1.23456, "1.2345")]
    [InlineData(-1.23459, "-1.2345")]
    [InlineData(1.239, "1.239")]
    [InlineData(1.2, "1.2")]
    [InlineData(-12.0, "-12")]
    [InlineData(0.0, "0")]
    [InlineData(1234567.891, "1234567.891")]
    [InlineData(10000000000.0, "10000000000")]
    [InlineData(-9876543210.12345, "-9876543210.1234")]
    public void A_coordinate_is_cut_to_four_decimals_never_rounded_up_and_never_scientific(double value, string expected)
    {
        Assert.Equal(expected, CoordinateText.Trim(value));
    }

    [Fact]
    public void Negative_zero_and_a_number_below_the_last_decimal_are_written_as_zero()
    {
        Assert.Equal("0", CoordinateText.Trim(-0.0));
        Assert.Equal("0", CoordinateText.Trim(-0.00004));
        Assert.Equal("-0.004", CoordinateText.Trim(-0.004));
    }

    [Fact]
    public void A_number_that_is_not_a_position_is_written_as_it_is()
    {
        Assert.Equal("NaN", CoordinateText.Trim(double.NaN));
        Assert.Equal("Infinity", CoordinateText.Trim(double.PositiveInfinity));
    }

    [Fact]
    public void A_position_is_written_in_the_layout_of_the_game()
    {
        Assert.Equal("X:0 Y:98.6301 Z:-60.0006", CoordinateText.Vector(0, 98.63016662435712, -60.00068557204577));
    }

    [Fact]
    public void The_text_is_the_same_in_every_culture()
    {
        CultureInfo before = Thread.CurrentThread.CurrentCulture;
        try
        {
            Thread.CurrentThread.CurrentCulture = new CultureInfo("de-DE");

            Assert.Equal("X:1234.5 Y:-0.5 Z:7", CoordinateText.Vector(1234.5, -0.5, 7));
        }
        finally
        {
            Thread.CurrentThread.CurrentCulture = before;
        }
    }
}
