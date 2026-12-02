# 09. Seguridad

> Estado: **Fase 1**. Ajustado a las decisiones de Will: sin autenticación, credenciales en texto plano.

## Lo que sí se implementa

- **Prevención de SQL injection**: EF Core y Npgsql con parámetros; ningún SQL concatenado con entrada del usuario. No hay endpoint de SQL libre.
- **Validación de entradas** con FluentValidation (longitudes del DDL, CHECKs, formato de correo, JSON).
- **Sin ejecución**: la app no ejecuta procedimientos, pipelines ni consultas de origen.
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
| Operador declarado, no autenticado | El log dice quién *dice* ser el operador | Se registra también IP y equipo |
