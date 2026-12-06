# Task 003 — Modelo Médicos: tabla + DTO/entidad + repositorios

## Objetivo
Introducir el modelo de Médicos necesario para construir el catálogo oficial unificado (Sedes×Médicos).

## Alcance
- Crear la tabla `Medicos` en SQL local con el esquema MVP definido en el diseño:
  - `Id INT IDENTITY` (PK)
  - `SedeId INT` (FK lógica a `Sedes.Id`)
  - `Nombre`
  - `Especialidad`
  - `DescripcionHorario` (string con el horario consolidado)
  - `MetodosPago`
  - `DescripcionConsultorio` (string con consultorio+piso+acceso, consolidado)
- Crear DTO/entidad de médico (p.ej. `MedicoDto`) con los campos anteriores.
- Definir `IMedicosRepository` con contrato KISS:
  - `GetSingleAsync(ct)` (MVP: 1 médico).
- Implementar repositorios:
  - `SqlServerMedicosRepository` (obligatorio para MVP)
  - `FirestoreMedicosRepository` (si el proyecto mantiene paridad Firestore/SQL; respetar el patrón actual)

## Fuera de alcance
- Tool `get_official_faq`.
- Lógica de join en el bot.

## Criterios de aceptación
- La tabla `Medicos` existe en SQL y se puede leer vía `SqlServerMedicosRepository.GetSingleAsync`.
- El DTO/entidad mapea todos los campos.
- `Medico.SedeId` está disponible para ejecutar el join con `Sede.Id`.

## Notas
- El diseño asume relación 1:1 por llave `Medico.SedeId ↔ Sede.Id`.