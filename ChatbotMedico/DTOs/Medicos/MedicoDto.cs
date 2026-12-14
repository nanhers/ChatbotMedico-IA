// Spec: C:\Users\pc\source\repos\ChatbotMedico\specs\faq_catalogo_centralizado\tasks\003-modelo-medicos-crear-tabla-dto-repositorio.md
namespace ChatbotMedico.DTOs.Medicos;

public sealed class MedicoDto
{
    public int Id { get; set; }
    public int SedeId { get; set; }
    public string Nombre { get; set; } = string.Empty;
    public string Especialidad { get; set; } = string.Empty;
    public string DescripcionHorario { get; set; } = string.Empty;
    public string MetodosPago { get; set; } = string.Empty;
    public string DescripcionConsultorio { get; set; } = string.Empty;

    // Disponibilidad / agendamiento
    public int? DuracionConsultaMinutos { get; set; }
    public int? VentanaAgendamientoDias { get; set; }
}
