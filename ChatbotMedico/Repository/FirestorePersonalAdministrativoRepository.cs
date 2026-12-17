using ChatbotMedico.DTOs.PersonalAdministrativo;
using ChatbotMedico.Repository.Interfaces;
using Google.Cloud.Firestore;

namespace ChatbotMedico.Repository;

public sealed class FirestorePersonalAdministrativoRepository : IPersonalAdministrativoRepository
{
    private const string CollectionName = "personalAdministrativo";

    private readonly FirestoreDb _db;
    private readonly ILogger<FirestorePersonalAdministrativoRepository> _logger;

    public FirestorePersonalAdministrativoRepository(FirestoreDb db, ILogger<FirestorePersonalAdministrativoRepository> logger)
    {
        _db = db;
        _logger = logger;
    }

    public async Task<PersonalAdministrativoDto?> GetSingleAsync(CancellationToken ct)
    {
        try
        {
            QuerySnapshot snapshot = await _db.Collection(CollectionName)
                .Limit(1)
                .GetSnapshotAsync(ct);

            DocumentSnapshot? doc = snapshot.Documents.FirstOrDefault();
            if (doc is null || !doc.Exists)
                return null;

            // MVP: Id puede ser 0 si aún no se maneja en Firestore.
            int id = 0;

            List<int> medicoIds = doc.ContainsField("medicoIds")
                ? (doc.GetValue<List<int>>("medicoIds") ?? new List<int>())
                : new List<int>();

            return new PersonalAdministrativoDto
            {
                Id = id,
                Nombre = doc.ContainsField("nombre") ? (doc.GetValue<string>("nombre") ?? string.Empty) : string.Empty,
                DescripcionHorario = doc.ContainsField("descripcionHorario") ? (doc.GetValue<string>("descripcionHorario") ?? string.Empty) : string.Empty,
                DescripcionTelefonosAtencion = doc.ContainsField("descripcionTelefonosAtencion") ? (doc.GetValue<string>("descripcionTelefonosAtencion") ?? string.Empty) : string.Empty,
                MedicoIds = medicoIds
            };
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Firestore: no se pudo leer personalAdministrativo");
            throw;
        }
    }
}
