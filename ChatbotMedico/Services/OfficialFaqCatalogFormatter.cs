// Spec: C:\Users\pc\source\repos\ChatbotMedico\specs\faq_catalogo_centralizado\tasks\006-formato-catalogo-oficial-system-message.md
using System.Text;
using ChatbotMedico.DTOs.Medicos;
using ChatbotMedico.DTOs.Sedes;

namespace ChatbotMedico.Services;

public static class OfficialFaqCatalogFormatter
{
    public static string FormatV1(string generatedAtDay, SedeDto sede, MedicoDto medico)
    {
        if (string.IsNullOrWhiteSpace(generatedAtDay))
            generatedAtDay = string.Empty;

        sede ??= new SedeDto();
        medico ??= new MedicoDto();

        var sb = new StringBuilder();

        sb.Append("<official_faq_catalog version=\"v1\" generated_at=\"")
            .Append(EscapeAttr(generatedAtDay))
            .Append("\">\n");

        sb.Append("  <sede id=\"")
            .Append(EscapeAttr(sede.Id.ToString()))
            .Append("\" name=\"")
            .Append(EscapeAttr(sede.Name))
            .Append("\">\n");
        sb.Append("    <address>").Append(EscapeText(sede.Address)).Append("</address>\n");
        sb.Append("    <google_maps_url>").Append(EscapeText(sede.GoogleMapsUrl ?? string.Empty)).Append("</google_maps_url>\n");
        sb.Append("  </sede>\n");

        sb.Append("  <medico id=\"")
            .Append(EscapeAttr(medico.Id.ToString()))
            .Append("\" sede_id=\"")
            .Append(EscapeAttr(medico.SedeId.ToString()))
            .Append("\">\n");
        sb.Append("    <nombre>").Append(EscapeText(medico.Nombre)).Append("</nombre>\n");
        sb.Append("    <especialidad>").Append(EscapeText(medico.Especialidad)).Append("</especialidad>\n");
        sb.Append("    <descripcion_consultorio>").Append(EscapeText(medico.DescripcionConsultorio)).Append("</descripcion_consultorio>\n");
        sb.Append("    <descripcion_horario>").Append(EscapeText(medico.DescripcionHorario)).Append("</descripcion_horario>\n");
        sb.Append("    <metodos_pago>").Append(EscapeText(medico.MetodosPago)).Append("</metodos_pago>\n");
        sb.Append("  </medico>\n");

        sb.Append("  <join_rules>\n");
        sb.Append("    Medico.SedeId ↔ Sede.Id\n");
        sb.Append("  </join_rules>\n");

        sb.Append("  <response_rules>\n");
        sb.Append("    Responde solo con esta información y solo para estas FAQ permitidas: horario, consultorio, ubicación/sedes, doctora, especialidad y métodos de pago.\n");
        sb.Append("    Si el usuario pregunta algo fuera de esa lista, o no se puede debes responder estrictamente usando reply_message con este mensaje exacto: \\\"Disculpa, por ahora solo puedo ayudarte a agendar, cancelar o reprogramar una cita, y responder consultas sobre horario, consultorio, ubicación/sedes, doctora, especialidad y métodos de pago. ¿En qué te puedo apoyar?\\.\n");
        sb.Append("  </response_rules>\n");

        sb.Append("</official_faq_catalog>");

        return sb.ToString();
    }

    private static string EscapeAttr(string input)
    {
        if (string.IsNullOrEmpty(input)) return string.Empty;
        return input
            .Replace("&", "&amp;")
            .Replace("\"", "&quot;")
            .Replace("<", "&lt;")
            .Replace(">", "&gt;");
    }

    private static string EscapeText(string input)
    {
        if (string.IsNullOrEmpty(input)) return string.Empty;
        return input
            .Replace("&", "&amp;")
            .Replace("<", "&lt;")
            .Replace(">", "&gt;");
    }
}
