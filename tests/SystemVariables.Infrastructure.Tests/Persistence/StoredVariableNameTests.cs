using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using SmartSentinelEye.SystemVariables.Domain.Variable;
using SmartSentinelEye.SystemVariables.Infrastructure.Persistence;

namespace SmartSentinelEye.SystemVariables.Infrastructure.Tests.Persistence;

public class StoredVariableNameTests
{
    [Fact]
    public void A_stored_name_with_a_non_ASCII_letter_loads_instead_of_failing_the_read()
    {
        var converter = BuildModel()
            .FindEntityType(typeof(SmartSentinelEye.SystemVariables.Domain.Variable.Variable))!
            .FindProperty(nameof(SmartSentinelEye.SystemVariables.Domain.Variable.Variable.Name))!
            .GetValueConverter()!;

        var name = (VariableName)converter.ConvertFromProvider("Temperatur_Ofen_ä")!;

        name.Value.ShouldBe("Temperatur_Ofen_ä");
    }

    private static IModel BuildModel()
    {
        var options = new DbContextOptionsBuilder<SystemVariablesDbContext>()
            .UseNpgsql("Host=unused;Database=unused;Username=unused;Password=unused")
            .Options;
        using SystemVariablesDbContext context = new(options);
        return ((IInfrastructure<IServiceProvider>)context).Instance
            .GetService(typeof(IDesignTimeModel)) is IDesignTimeModel designTimeModel
            ? designTimeModel.Model
            : throw new InvalidOperationException("The design-time model is unavailable.");
    }
}
