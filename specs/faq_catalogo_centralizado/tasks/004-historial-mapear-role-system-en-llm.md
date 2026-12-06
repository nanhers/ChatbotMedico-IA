# Task 004 — Historial: mapear `role=system` hacia el LLM

## Objetivo
Permitir que el historial incluya mensajes `role=system` (en particular `official_faq_catalog`) dentro del request al LLM, sin romper compatibilidad con el mapeo actual.

## Alcance
- Extender la función de mapeo de historial a mensajes del LLM (p.ej. `TryMapHistoryMessageToLlmMessage`) para incluir:
  - `role=user`
  - `role=model` → `assistant`
  - `role=system` → `system`
- Definir/confirmar cómo se identifica en texto el mensaje de catálogo (ver Task 006 para el formato), pero en esta tarea el foco es el soporte de `role=system`.

## Fuera de alcance
- Construcción del catálogo.
- Persistencia del catálogo.

## Criterios de aceptación
- Mensajes `role=system` almacenados en el historial se incluyen en el `LlmRequestDto` con rol `system`.
- Mensajes con roles no reconocidos continúan comportándose como hoy (ignorados o conforme a la política actual), sin fallar.

## Notas
- El diseño indica explícitamente que hoy se ignoran roles distintos de `user` y `model`, y se requiere extenderlo.