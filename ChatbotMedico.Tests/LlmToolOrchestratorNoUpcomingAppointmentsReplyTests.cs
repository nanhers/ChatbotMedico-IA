using ChatbotMedico.Application;
using Xunit;

namespace ChatbotMedico.Tests;

public sealed class LlmToolOrchestratorNoUpcomingAppointmentsReplyTests
{
    [Fact]
    public void BuildNoUpcomingAppointmentsReply_CasoCompleto_AplicaNegritasYHorario()
    {
        string reply = Invoke(nombre: "Ana", telefonos: "81 1234 5678", horario: "L-V 9:00-18:00");

        Assert.Contains("*Ana*", reply);
        Assert.Contains(" al *81 1234 5678*", reply);
        Assert.Contains(" (L-V 9:00-18:00).", reply);
    }

    [Fact]
    public void BuildNoUpcomingAppointmentsReply_SinNombre_NoIncluyeNegritasVacias_YEsCoherente()
    {
        string reply = Invoke(nombre: "", telefonos: "81 1234 5678", horario: "L-V 9:00-18:00");

        Assert.DoesNotContain("**", reply);
        Assert.DoesNotContain("* *", reply);
        Assert.Contains("nuestra asistente al *81 1234 5678*", reply);
        Assert.EndsWith(".", reply);
    }

    [Fact]
    public void BuildNoUpcomingAppointmentsReply_SinTelefonos_AunqueHayaHorario_OmiteAlYOmiteHorario()
    {
        string reply = Invoke(nombre: "Ana", telefonos: "", horario: "L-V 9:00-18:00");

        Assert.DoesNotContain(" al ", reply);
        Assert.DoesNotContain("(", reply);
        Assert.DoesNotContain(")", reply);
        Assert.EndsWith(".", reply);
    }

    [Fact]
    public void BuildNoUpcomingAppointmentsReply_ConTelefonos_SinHorario_OmiteParentesis()
    {
        string reply = Invoke(nombre: "Ana", telefonos: "81 1234 5678", horario: "");

        Assert.Contains(" al *81 1234 5678*", reply);
        Assert.DoesNotContain("(", reply);
        Assert.DoesNotContain(")", reply);
        Assert.EndsWith(".", reply);
    }

    [Fact]
    public void BuildNoUpcomingAppointmentsReply_SinTelefonosNiHorario_OmiteTodoYTerminaEnPunto()
    {
        string reply = Invoke(nombre: "", telefonos: "", horario: "");

        Assert.DoesNotContain(" al ", reply);
        Assert.DoesNotContain("(", reply);
        Assert.DoesNotContain(")", reply);
        Assert.EndsWith(".", reply);
    }

    private static string Invoke(string? nombre, string? telefonos, string? horario)
    {
        var mi = typeof(LlmToolOrchestrator)
            .GetMethod("BuildNoUpcomingAppointmentsReply", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);

        Assert.NotNull(mi);

        object? result = mi!.Invoke(null, new object?[] { nombre, telefonos, horario });
        Assert.IsType<string>(result);

        return (string)result!;
    }
}
