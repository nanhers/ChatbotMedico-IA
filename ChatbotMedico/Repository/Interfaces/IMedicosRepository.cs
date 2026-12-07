// Spec: C:\Users\pc\source\repos\ChatbotMedico\specs\faq_catalogo_centralizado\tasks\003-modelo-medicos-crear-tabla-dto-repositorio.md
using ChatbotMedico.DTOs.Medicos;

namespace ChatbotMedico.Repository.Interfaces;

public interface IMedicosRepository
{
    Task<MedicoDto?> GetSingleAsync(CancellationToken ct);
}
