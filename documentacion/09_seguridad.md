# 09. Seguridad

> Estado: **Fase 1**. Ajustado a las decisiones de Will: sin autenticación, credenciales en texto plano.

## Lo que sí se implementa

- **Prevención de SQL injection**: EF Core y Npgsql con parámetros; ningún SQL concatenado con entrada del usuario en la BD principal.
- **SQL libre solo en Exploración ETL** (2026-12-03): se ejecuta en las conexiones secundarias con el usuario de la conexión, en una transacción de solo lectura que siempre se revierte, con filtro de sentencias de lectura, límite de filas y timeouts, y queda en la bitácora. Ver [15](15_modulo_exploracion.md).
- **Validación de entradas** con FluentValidation (longitudes del DDL, CHECKs, formato de correo, JSON).
- **Sin ejecución del ETL**: la app no ejecuta procedimientos ni pipelines. Las consultas de origen solo se ejecutan a mano, en solo lectura, desde Exploración ETL.
- **Tablas operativas protegidas**: sin endpoints de escritura salvo checkpoint controlado.
- **Sin borrados en cascada no autorizados**: confirmación explícita y análisis de impacto.
- **HTTPS** en el despliegue (Kestrel o proxy inverso).
- **CORS** restringido al origen del frontend.
- **Bitácora en archivo** de toda operación de escritura (operador declarado, IP, fecha, plan, resultado).

## Riesgos aceptados por decisión de Will

| Riesgo | Consecuencia | Mitigación posible sin contradecir la decisión |
|---|---|---|
| Sin login | Cualquiera con acceso de red a la app puede leer y modificar la configuración ETL | Publicar la app solo en red interna/VPN; restringir por IP en el servidor web |
| Credenciales en texto plano en UI, API, JSON y log | Contraseñas visibles para quien acceda | El log de auditoría puede omitir `valor_propiedad` de propiedades sensibles (D3), sin enmascarar en la UI |
| Usuario de BD con permisos de escritura | La app puede modificar `control` | Recomendar un rol de BD con permisos solo sobre `control` y sin DELETE en tablas operativas |
| SQL libre sobre BD origen/destino sin login | Quien acceda a la app puede leer datos de las BD secundarias con el usuario configurado | Dar a esas conexiones un usuario de solo lectura; dejar `Exploracion:SoloLectura=true` |
| Operador declarado, no autenticado | El log dice quién *dice* ser el operador | Se registra también IP y equipo |
