# Task 002 — Modelo Sedes: agregar `Id` y soportar SQL `IDENTITY`

## Objetivo
Alinear Sedes al diseño agregando un identificador estable (`Id`) para permitir el join determinista `Medico.SedeId ↔ Sede.Id`.

## Alcance
- Extender el modelo/DTO de sede (p.ej. `SedeDto`) para incluir `Id`.
- Actualizar la persistencia SQL local:
  - Agregar columna `Id INT IDENTITY` a la tabla `Sedes`.
  - Asegurar que el repositorio SQL (p.ej. `SqlServerSedesRepository`) mapea el `Id`.
- Mantener el contrato singular existente: `ISedesRepository.GetSingleAsync(ct)`.

## Fuera de alcance
- Crear/actualizar datos de médicos.
- Cambios de comportamiento del bot.

## Criterios de aceptación
- Existe `Sedes.Id` en SQL como `INT IDENTITY`.
- `SedeDto.Id` (o equivalente) se llena al leer desde SQL.
- El contrato `GetSingleAsync` sigue funcionando y devuelve una sede con `Id`.

## Notas
- El diseño asume MVP con 1 sede, pero el `Id` es requisito técnico para el join.