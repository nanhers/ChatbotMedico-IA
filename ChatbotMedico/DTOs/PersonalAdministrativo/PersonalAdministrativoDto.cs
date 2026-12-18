namespace ChatbotMedico.DTOs.PersonalAdministrativo;

public sealed class PersonalAdministrativoDto
{
    public int Id { get; set; }
    public string Nombre { get; set; } = string.Empty;
    public string DescripcionHorario { get; set; } = string.Empty;
    public string DescripcionTelefonosAtencion { get; set; } = string.Empty;
    public List<int> MedicoIds { get; set; } = new();
}
