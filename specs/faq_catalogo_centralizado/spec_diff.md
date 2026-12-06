# Spec Diff — FAQ por catálogo centralizado (WhatsApp)

## 1. Resumen Ejecutivo & Contexto
El asistente **ChatbotMedico** en WhatsApp debe responder **preguntas frecuentes (FAQ)** de pacientes usando **información oficial**.

La funcionalidad previa de **ubicación/dirección/sedes** debe quedar **incluida** dentro de esta capacidad de FAQ, de forma que el paciente perciba una experiencia unificada (mismo comportamiento y mismas reglas de respuesta).

Este documento describe las **especificaciones funcionales** y el **cambio de comportamiento** requerido para habilitar esta capacidad.

---

## 2. Objetivos y No-Objetivos (Scope)

### Dentro del Alcance (In-Scope)
- [ ] El asistente **debe** responder por WhatsApp preguntas frecuentes sobre:
  - [ ] **Horario de consulta**.
  - [ ] **Consultorio** (incluye “¿dónde es la consulta?”).
  - [ ] **Métodos de pago**.
  - [ ] **Doctora** (nombre).
  - [ ] **Especialidad**.
  - [ ] **Ubicación/dirección/sedes** (se considera parte del mismo conjunto de FAQ).
- [ ] El asistente **debe** responder con información **oficial** (no inventada).
- [ ] El asistente **debe** mantener una experiencia consistente entre todos los temas (incluida ubicación).


---

## 3. Información que el asistente debe poder entregar

### 3.1 Temas soportados
El asistente debe reconocer y responder los siguientes temas:
- Horario de consulta
- Consultorio
- Métodos de pago
- Doctora (nombre)
- Especialidad
- Ubicación / dirección / sedes

### 3.2 Reglas generales de respuesta
- El asistente **debe** responder en lenguaje claro, breve y orientado a paciente.
- El asistente **debe** responder únicamente con información oficial.
- El asistente **no debe** inventar datos ni “completar” información faltante.
- Si la información oficial no está disponible, el asistente **debe** responder con un mensaje de contingencia configurado por la clínica.

---

## 4. Comportamiento funcional esperado

### 4.1 Identificación del tema
- Cuando el paciente envía un mensaje, el asistente **debe** determinar si corresponde a uno de los temas soportados.
- Si el mensaje puede corresponder a más de un tema, el asistente **debe** poder responder todos los temas que estén disponibles en los catálogos oficiales.

### 4.2 Absorción de “ubicación” dentro de FAQ
- Cuando el paciente pregunte por ubicación/dirección/sedes, el asistente **debe** responder bajo las mismas reglas y formato general que el resto de FAQ.
- El asistente **no debe** tener un comportamiento separado o “especial” para ubicación que contradiga las reglas generales de FAQ.

---

## 5. Criterios de Aceptación y Casos de Uso (Gherkin)

### FAQ-001 — Respuesta de horario de consulta
- **Dado** que el paciente escribe una pregunta sobre el horario de consulta.
- **Cuando** el asistente identifica que el tema es “Horario de consulta”.
- **Entonces** el asistente debe responder con el horario de consulta oficial.

### FAQ-002 — Respuesta de consultorio
- **Dado** que el paciente pregunta “¿dónde es la consulta?” o equivalente.
- **Cuando** el asistente identifica que el tema es “Consultorio”.
- **Entonces** el asistente debe responder con la información oficial del consultorio.

### FAQ-003 — Respuesta de métodos de pago
- **Dado** que el paciente pregunta por métodos de pago.
- **Cuando** el asistente identifica que el tema es “Métodos de pago”.
- **Entonces** el asistente debe responder con los métodos de pago oficiales.

### FAQ-004 — Respuesta de doctora (nombre)
- **Dado** que el paciente pregunta por el nombre de la doctora.
- **Cuando** el asistente identifica que el tema es “Doctora”.
- **Entonces** el asistente debe responder con el nombre oficial de la doctora.

### FAQ-005 — Respuesta de especialidad
- **Dado** que el paciente pregunta por la especialidad.
- **Cuando** el asistente identifica que el tema es “Especialidad”.
- **Entonces** el asistente debe responder con la especialidad oficial.

### FAQ-006 — Respuesta de ubicación/dirección/sedes
- **Dado** que el paciente pregunta por la ubicación/dirección/sedes.
- **Cuando** el asistente identifica que el tema es “Ubicación”.
- **Entonces** el asistente debe responder con la dirección o sedes oficiales.

### FAQ-007 — Tema no reconocido
- **Dado** que el paciente hace una pregunta que no corresponde a ningún tema soportado.
- **Cuando** el asistente no puede identificar el tema.
- **Entonces** el asistente debe responder con el siguiente texto, sin cambios:
  - "Disculpa, por ahora solo puedo ayudarte a agendar, cancelar o reprogramar una cita, y responder consultas sobre horario, consultorio, ubicación/sedes, doctora, especialidad y métodos de pago. ¿En qué te puedo apoyar?"
- **Y** el asistente no debe inventar una respuesta.

### FAQ-008 — Información oficial no disponible
- **Dado** que el paciente pregunta por un tema soportado.
- **Cuando** la información oficial para ese tema no está disponible.
- **Entonces** el asistente debe responder con el siguiente texto, sin cambios:
  - "En este momento no tengo disponible esa información. Por favor, intenta nuevamente más tarde."
- **Y** el asistente no debe inventar una respuesta.

