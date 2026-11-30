-- ============================================================================
-- 26/11/2026 — Datos en MAYÚSCULAS (observación del docente).
--
-- Desde ahora el sistema guarda en mayúsculas todos los datos de texto que
-- escribe una persona: nombres, descripciones, observaciones, referencias.
-- Lo hace la aplicación al guardar (atributo [EnMayusculas]). Esta migración
-- pasa a mayúsculas lo que ya estaba cargado, para que no queden listados
-- mezclados.
--
-- NO se tocan: correo, usuario y contraseña, teléfonos y documentos, estados y
-- tipos (valores fijos con CHECK), nombres de archivo ni la auditoría.
--
-- upper() depende de la configuración regional de la base: con algunas no
-- convierte las letras con tilde. Por eso se completan á é í ó ú ü ñ a mano.
--
-- Es idempotente: se puede correr varias veces sin romper nada.
-- ============================================================================

BEGIN;

CREATE FUNCTION pg_temp.mayus(t TEXT) RETURNS TEXT
    LANGUAGE sql IMMUTABLE AS
$$ SELECT translate(upper(t), 'áéíóúüñ', 'ÁÉÍÓÚÜÑ') $$;

UPDATE clientes SET
    nombre       = pg_temp.mayus(nombre),
    apellido     = pg_temp.mayus(apellido),
    razon_social = pg_temp.mayus(razon_social),
    direccion    = pg_temp.mayus(direccion);

UPDATE proveedores SET
    nombre    = pg_temp.mayus(nombre),
    contacto  = pg_temp.mayus(contacto),
    direccion = pg_temp.mayus(direccion);

UPDATE usuarios SET
    nombre   = pg_temp.mayus(nombre),
    apellido = pg_temp.mayus(apellido);

UPDATE vehiculos SET
    marca      = pg_temp.mayus(marca),
    modelo     = pg_temp.mayus(modelo),
    color      = pg_temp.mayus(color),
    num_motor  = pg_temp.mayus(num_motor),
    num_chasis = pg_temp.mayus(num_chasis);

UPDATE vehiculo_zonas          SET detalle = pg_temp.mayus(detalle);
UPDATE tipos_servicio          SET nombre = pg_temp.mayus(nombre), descripcion = pg_temp.mayus(descripcion);
UPDATE repuestos               SET nombre = pg_temp.mayus(nombre), descripcion = pg_temp.mayus(descripcion);
UPDATE categorias_repuesto     SET nombre = pg_temp.mayus(nombre);
UPDATE repuesto_compatibilidad SET marca  = pg_temp.mayus(marca),  modelo      = pg_temp.mayus(modelo);

UPDATE diagnosticos SET
    descripcion_falla      = pg_temp.mayus(descripcion_falla),
    observaciones_tecnicas = pg_temp.mayus(observaciones_tecnicas),
    comentario_cliente     = pg_temp.mayus(comentario_cliente);

UPDATE ordenes_trabajo        SET observaciones = pg_temp.mayus(observaciones);
UPDATE orden_servicios        SET nombre_libre  = pg_temp.mayus(nombre_libre), descripcion = pg_temp.mayus(descripcion);
UPDATE orden_repuestos        SET descripcion   = pg_temp.mayus(descripcion);
UPDATE compras                SET referencia    = pg_temp.mayus(referencia);
UPDATE pagos                  SET referencia    = pg_temp.mayus(referencia);
UPDATE ventas                 SET observaciones = pg_temp.mayus(observaciones);
UPDATE proformas              SET nit_razon_social = pg_temp.mayus(nit_razon_social);
UPDATE movimientos_inventario SET detalle       = pg_temp.mayus(detalle);

COMMIT;

-- Comprobacion: no debe quedar ningun nombre con minusculas
SELECT 'clientes'   AS tabla, count(*) AS con_minusculas FROM clientes       WHERE nombre ~ '[a-záéíóúñ]'
UNION ALL
SELECT 'servicios',            count(*)                  FROM tipos_servicio WHERE nombre ~ '[a-záéíóúñ]'
UNION ALL
SELECT 'repuestos',            count(*)                  FROM repuestos      WHERE nombre ~ '[a-záéíóúñ]';
