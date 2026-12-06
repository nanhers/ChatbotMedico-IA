# Proposal — FAQ por catálogos oficiales (WhatsApp)

## 1. Contexto

El sistema **ChatbotMedico** actualmente soporta:
- flujo conversacional para **agendar una nueva cita**, y
- respuestas de **ubicación/sedes** mediante un “catálogos oficiales” (según el spec base del repositorio). [1]

Se requiere extender el asistente de WhatsApp para responder **preguntas frecuentes (FAQ)** de pacientes consultando los **catálogos oficiales**, y que la funcionalidad previa de “ubicación” quede **absorbida** dentro de esta nueva capacidad (misma ruta/experiencia, un solo comportamiento coherente).

---

## 2. Objetivo

**Yo como**: Doctor / Clínica

**Quiero**: que el asistente de WhatsApp responda preguntas frecuentes (doctora, especialidad, consultorio, horario de consulta y métodos de pago) consultando los catálogos oficiales

**Para**: que los pacientes reciban respuestas inmediatas, correctas y actualizadas 24/7, sin que mi equipo tenga que contestar siempre las mismas dudas.

---

## 3. Alcance

### 3.1 In-Scope
- Responder FAQ por WhatsApp para:
  - **Horario de consulta**.
  - **Consultorio** (incluye “¿dónde es la consulta?”).
  - **Métodos de pago**.
  - **Doctora** (nombre).
  - **Especialidad**.
  - **Ubicación/dirección/sedes**: la capacidad existente se considera parte del mismo módulo de FAQ.

- Asegurar que el asistente **solo comparta información pública**.

