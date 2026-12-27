using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using SmartSentinelEye.SystemVariables.Domain.Variable;
using SmartSentinelEye.SystemVariables.Infrastructure.Persistence;

namespace SmartSentinelEye.SystemVariables.Infrastructure.Tests;

public class StoredNonFiniteNumberTests
{
    // Rows written before the boundary refused these must stay readable, or nobody can overwrite them.
    [Theory]
    [InlineData("Number|NaN", double.NaN)]
    [InlineData("Number|Infinity", double.PositiveInfinity)]
    [InlineData("Number|-Infinity", double.NegativeInfinity)]
    public void A_stored_number_that_is_not_finite_still_loads(string column, double expected)
    {
        var value = Converter().ConvertFromProvider(column);

        value.ShouldBe(new VariableValue.NumberValue(expected));
    }

    private static ValueConverter Converter()
    {
        var options = new DbContextOptionsBuilder<SystemVariablesDbContext>()
            .UseNpgsql("Host=unused;Database=unused;Username=unused;Password=unused")
            .Options;
        using SystemVariablesDbContext context = new(options);
        return context.Model.FindEntityType(typeof(Variable))!.FindProperty(nameof(Variable.Value))!.GetValueConverter()!;
    }
}
