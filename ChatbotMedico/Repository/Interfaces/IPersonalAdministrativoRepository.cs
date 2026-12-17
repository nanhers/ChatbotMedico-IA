using ChatbotMedico.DTOs.PersonalAdministrativo;

namespace ChatbotMedico.Repository.Interfaces;

public interface IPersonalAdministrativoRepository
{
    Task<PersonalAdministrativoDto?> GetSingleAsync(CancellationToken ct);
}
