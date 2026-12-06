# Task 001 — Higiene: remover `consult_catalog` (hard remove)

## Objetivo
Eliminar por completo el tool `consult_catalog` del sistema, tal como lo define el diseño, para que el LLM ya no lo vea ni el backend lo enrute.

## Alcance
- Eliminar el registro del tool `consult_catalog` del “tool registry”/lista de tools expuestos al LLM.
- Eliminar el enrutamiento/case correspondiente en `ChatBot.ExecuteToolCall`.
- Eliminar los tipos y servicios asociados:
  - `ConsultCatalogArgsDto`
  - `ICatalogToolService`
  - Implementación concreta (p.ej. `CatalogToolService`)
- Actualizar cualquier documentación/prompt base que mencione `consult_catalog` (si vive en archivos de prompt o instrucciones del sistema).

## Fuera de alcance
- Implementar el nuevo tool `get_official_faq` (eso se cubre en tareas posteriores).

## Criterios de aceptación
- `consult_catalog` no aparece en la lista de tools disponibles para el LLM.
- Un tool-call entrante con nombre `consult_catalog` ya no es un caso soportado (debe manejarse conforme a la política actual de “tool desconocido”, sin reintroducir el tool).
- No quedan referencias compilables a `ConsultCatalogArgsDto`, `ICatalogToolService` ni a su implementación.

## Notas
- Esta tarea se ejecuta primero para evitar mantener dos mecanismos de FAQ/catálogo en paralelo.