using SmartSentinelEye.LayoutComposition.Domain.Layout;

namespace SmartSentinelEye.LayoutComposition.Domain.Tests.Layout;

public class GridCellCapAdversarialTests
{
    [Theory]
    [InlineData(4, 3)]
    [InlineData(2, 5)]
    [InlineData(9, 2)]
    [InlineData(2, 9)]
    [InlineData(9, 9)]
    public void From_keeps_the_cell_cap_refusal_text_when_both_sides_are_within_the_cap(int rows, int cols)
    {
        Should.Throw<ArgumentException>(() => GridDimensions.From(rows, cols))
            .Message.ShouldBe("rows * cols: a grid may not exceed 9 cells. (Parameter 'rows * cols')");
    }

    // Zeros only: a negative value's sign is culture-formatted in the message.
    [Theory]
    [InlineData(65536, 0, "cols must be >= 1; got 0. (Parameter 'cols')")]
    [InlineData(int.MaxValue, 0, "cols must be >= 1; got 0. (Parameter 'cols')")]
    [InlineData(0, 65536, "rows must be >= 1; got 0. (Parameter 'rows')")]
    [InlineData(0, int.MaxValue, "rows must be >= 1; got 0. (Parameter 'rows')")]
    public void From_reports_a_non_positive_side_before_an_oversized_one(int rows, int cols, string expected)
    {
        Should.Throw<ArgumentException>(() => GridDimensions.From(rows, cols))
            .Message.ShouldBe(expected);
    }

    [Theory]
    [InlineData(10, 1, "rows must be in [1, 9]; got 10. (Parameter 'rows')")]
    [InlineData(1, 10, "cols must be in [1, 9]; got 10. (Parameter 'cols')")]
    public void From_refuses_a_side_longer_than_the_cell_cap_with_the_per_side_message(int rows, int cols, string expected)
    {
        Should.Throw<ArgumentException>(() => GridDimensions.From(rows, cols))
            .Message.ShouldBe(expected);
    }
}
