# Task 007 — ChatBot: handler de tool-call `get_official_faq` (join + persistencia + reintento)

## Objetivo
Implementar el manejo completo del tool-call `get_official_faq` en el backend, siguiendo el flujo del diseño:
1) consultar repositorios,
2) hacer join Sedes×Médicos,
3) persistir `official_faq_catalog` como `role=system` (append-only),
4) reintentar ejecutando `InterpretAndScheduleAsync(mismo AiInterpretRequestDto)`.

## Alcance
- Extender `ChatBot.ExecuteToolCall` (o equivalente) para manejar el nombre `get_official_faq`.
- Implementar ejecución con `try/catch`:
  - Si falla cualquier paso (repositorios/join/persistencia), el backend debe invocar únicamente el tool `reply_message` con el texto EXACTO:
    - "En este momento no tengo disponible esa información. Por favor, intenta nuevamente más tarde."
  - En caso de fallo: terminar el procesamiento sin `AppendAsync` adicional y sin reintento.
- En caso OK:
  - Consultar `ISedesRepository.GetSingleAsync(ct)`.
  - Consultar `IMedicosRepository.GetSingleAsync(ct)`.
  - Ejecutar join determinista 1:1 por llave: `Medico.SedeId ↔ Sede.Id`.
  - Construir el `systemMessage` con el formato definido en Task 006.
  - Persistir el `systemMessage` en el historial como mensaje `role=system` (append-only).
  - Terminar ejecutando `InterpretAndScheduleAsync(mismo AiInterpretRequestDto)`.

## Fuera de alcance
- Cambios a `ChatHistoryService` para reemplazo de mensajes (se mantiene append-only).

## Criterios de aceptación
- Cuando el LLM llama `get_official_faq`, el sistema persiste un `role=system` con `<official_faq_catalog ...>` y reintenta el flujo.
- Si el tool falla, el usuario recibe el mensaje de contingencia exacto y no se persiste catálogo ni se reintenta.

## Notas
- El diseño acepta que el join+formateo vivan en capa de aplicación/bot como excepción pragmática.