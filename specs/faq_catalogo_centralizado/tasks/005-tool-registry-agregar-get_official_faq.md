# Task 005 — Tooling: registrar `get_official_faq` como tool del LLM

## Objetivo
Exponer un nuevo tool-call `get_official_faq` al LLM, al mismo nivel que `reply_message` y `schedule_appointment`.

## Alcance
- Definir el tool `get_official_faq` en el registry/lista de tools:
  - Nombre exacto: `get_official_faq`
  - Sin argumentos (salvo que el proyecto tenga un estándar de args vacíos).
  - Descripción (debe quedar explícita para guiar al LLM):
    - Propósito: hidratar contexto oficial para responder **preguntas frecuentes** (FAQ) sobre la clínica/doctora.
    - El LLM DEBE invocarlo **solo** cuando se cumplan ambas:
      1) El usuario haga una pregunta FAQ (ver lista abajo), y
      2) No exista en el contexto un mensaje `role=system` con `<official_faq_catalog ... generated_at="yyyy-MM-dd">` vigente para el día actual (`generated_at == currentDate_day`).

- Definir explícitamente qué se considera “pregunta frecuente (FAQ)” para disparar este tool:
  - Horario de consulta (incluye días/horas y variaciones).
  - Consultorio / ubicación interna (p.ej. consultorio, piso, acceso) — vía `DescripcionConsultorio`.
  - Ubicación / sede (dirección y link de Google Maps).
  - Doctora / médico (nombre).
  - Especialidad.
  - Métodos de pago y facturación.

- Asegurar que el prompt base/instrucciones del sistema describen el comportamiento esperado del LLM:
  - Si existe `official_faq_catalog` vigente: responder con `reply_message` usando SOLO esa información.
  - Si NO existe catálogo vigente y el usuario preguntó una FAQ: invocar `get_official_faq`.
  - Si el usuario pregunta algo fuera de FAQ (p.ej. temas clínicos, diagnósticos, tratamientos): NO invocar `get_official_faq` y aplicar el guardrail actual (o el mensaje de contingencia definido en el diseño).

## Fuera de alcance
- Implementación del handler en `ExecuteToolCall` (ver Task 007).

## Criterios de aceptación
- El LLM puede emitir tool-call `get_official_faq`.
- `consult_catalog` ya no está presente (depende de Task 001).

## Notas
- La política de “vigencia” la decide el LLM comparando `generated_at` vs `currentDate_day` (se detalla en el diseño).