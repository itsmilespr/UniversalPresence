# Host propio de portadas

Discord solo muestra una imagen que pueda descargar por HTTPS: no puede leer un archivo de tu
disco. Por eso la app, cuando extrae la carátula de una canción, la sube a un alojamiento
público y publica ese enlace.

Sin configurar nada se usa **Litterbox (catbox.moe)**, que es gratis y no pide cuenta, pero
borra cada archivo a las 72 h y a veces limita las subidas. El **host propio** es la alternativa
permanente: un pequeño servidor que despliegas tú (una sola vez) y al que la app sube las
portadas con un token. Los enlaces no caducan, nadie más los usa y solo se guardan imágenes de
carátulas.

## Es gratis y no pide tarjeta

El worker usa **Cloudflare Workers** con **Workers KV**. En el plan gratuito de Cloudflare:

| Recurso | Incluido gratis | Qué pasa al pasarse |
| --- | --- | --- |
| Peticiones al worker | 100 000 al día | Cloudflare devuelve un error 1027 |
| Almacenamiento (KV) | 1 GB | Las escrituras fallan |
| Lecturas de KV | 100 000 al día | Las lecturas fallan |
| Escrituras de KV | 1000 al día | Las escrituras fallan |
| Listados / borrados de KV | 1000 al día (cada uno) | Las operaciones fallan |

**No hay factura:** el plan gratuito rechaza las peticiones cuando llega al límite, no cobra
el exceso. Y no hace falta tarjeta ni cuenta de pago para activar Workers ni KV (a diferencia
de R2, el almacenamiento de objetos de Cloudflare, que sí pide tarjeta).

El worker se queda muy por debajo de esos límites:

- Guarda como mucho **300 portadas de 2 MB** (600 MB en el peor caso, con 400 MB de margen).
- Una subida gasta **1 escritura** y **1 listado** de KV (más 1 borrado por cada portada antigua que se purga).
- Con uso normal (una portada por canción, y muchas se repiten) son unas 100–200 subidas al
  día, muy lejos de las 1000.

> **Nota sobre propagación:** Workers KV es eventualmente consistente entre países (puede tardar
> unos segundos —hasta ~60 s según Cloudflare— en replicarse a otros centros de datos). Si al
> estrenar una canción Discord aún no ve la portada recién subida, la app usa mientras tanto la
> búsqueda en catálogos o reintenta en el siguiente cambio.

Si algún día llegaras al límite de escrituras, el worker responde con error: la app avisa en el
log y sigue mostrando la portada en caché. No se cobra nada.

## Qué necesitas

- Una cuenta gratuita de [Cloudflare](https://dash.cloudflare.com/sign-up).
- Node.js 18 o superior, solo para el comando de despliegue.

No hace falta tarjeta, dominio propio ni base de datos.

## Desplegarlo en cinco minutos

El worker está en [`worker.js`](worker.js) y el manifiesto en [`manifest.json`](manifest.json).
Se despliega con Wrangler:

```bash
# 1. Proyecto vacío para Wrangler
npm create cloudflare@latest universal-presence-covers -- --type=hello-world
cd universal-presence-covers

# 2. Espacio de nombres de KV donde se guardan las portadas.
#    El comando imprime un id: cópialo para el paso 3.
npx wrangler kv namespace create COVERS
```

Copia `worker.js` dentro del proyecto (por ejemplo como `src/index.js`) y deja `wrangler.toml`
así, con el id que imprimió el paso 2:

```toml
name = "universal-presence-covers"
main = "src/index.js"
compatibility_date = "2026-11-19"

[[kv_namespaces]]
binding = "COVERS"
id = "EL_ID_QUE_IMPRIMIO_WRANGLER"
```

El binding **tiene que llamarse `COVERS`**: es el nombre que usa el worker.

```bash
# 3. Token de subida (invéntalo: es la contraseña del servidor)
npx wrangler secret put UPLOAD_TOKEN

# 4. Publicar
npx wrangler deploy
```

Al terminar, Wrangler imprime la URL del worker, parecida a:

```
https://universal-presence-covers.TU-SUBDOMINIO.workers.dev
```

## Conectarlo con la app

1. Clic derecho en el icono de la bandeja → **Ajustes…** → **Portadas**.
2. **Modo de subida**: `SelfHosted`.
3. **URL del host propio**: la URL que imprimió Wrangler, sin `/upload` al final
   (por ejemplo `https://universal-presence-covers.TU-SUBDOMINIO.workers.dev`).
4. **Token / Client-ID**: el valor que escribiste en `UPLOAD_TOKEN`.
5. Pulsa **Probar servidor**. La app sube una imagen de prueba y la borra; si todo está bien,
   avisa de que el servidor funciona. Si responde 401, el token no coincide.
6. **Guardar**.

El token se guarda cifrado con DPAPI en `secrets.dpapi.json`, nunca en claro en `config.json`.
Si pones `"Artwork": { "UploadMode": "None" }` no se sube nada.

También puedes indicar la URL base por archivo en lugar de la ventana, en `config.json`:

```json
{ "Artwork": { "UploadMode": "SelfHosted", "UploadUrl": "https://tu-worker.workers.dev" } }
```

## Qué expone

| Ruta | Método | Qué hace |
| --- | --- | --- |
| `/upload` | `POST` | Recibe la imagen (cuerpo binario o `multipart/form-data`) con la cabecera `X-Upload-Token`. Devuelve `{ "url": "https://…/covers/<id>.<ext>" }`. |
| `/covers/<id>.<ext>` | `GET`, `HEAD` | Sirve la portada con caché de un año. |
| `/covers/<id>.<ext>` | `DELETE` | Borra una portada concreta (requiere el token). Lo usa el botón **Probar servidor**. |

Controles del worker:

- Solo acepta imágenes: comprueba los primeros bytes del archivo (JPEG, PNG, GIF, WebP) y
  guarda el tipo que dicen esos bytes, no el que declara el cliente. Un archivo de 2 MB como
  máximo.
- El token se compara en tiempo constante.
- Las claves empiezan por la fecha de subida y llevan un UUID, así que no se puede adivinar ni
  sobrescribir una portada.
- **Retención**: tras cada subida conserva las 300 portadas más recientes y borra las más
  antiguas. Con el uso normal de una persona eso son meses de historial.
- Si una portada ya se borró, la app lo detecta al revalidarla y la vuelve a subir.

## Mantenimiento

- **Cambiar el token**: `npx wrangler secret put UPLOAD_TOKEN` y escribe el nuevo valor también
  en Ajustes.
- **Vaciar las portadas**: `npx wrangler kv key list --namespace-id EL_ID` para ver las claves y
  `npx wrangler kv key delete --namespace-id EL_ID <clave>` para borrar una, o hazlo desde el
  panel de Cloudflare (Workers KV). La app vuelve a subir lo que necesite.
- **Dominio propio** (opcional): en Cloudflare → Workers → tu worker → *Settings* → *Domains
  & Routes* → *Add custom domain*. Luego usa esa URL en Ajustes.
- **Actualizar el worker**: vuelve a copiar `worker.js` y ejecuta `npx wrangler deploy`.

## Privacidad

Al host solo llegan las imágenes que la app decide publicar: la carátula extraída del
reproductor, el icono del programa, el icono del sitio web o una portada tuya. No se envían
títulos, artistas, historial ni ningún dato de la cuenta. Los enlaces son públicos (Discord
necesita descargarlos), así que cualquiera que los tenga puede ver esa imagen: no subas
carátulas privadas.

## Si algo falla

| Síntoma | Causa habitual |
| --- | --- |
| «El servidor rechazó la clave» | El token de Ajustes no es el `UPLOAD_TOKEN` del worker. |
| «No se pudo contactar con el servidor» | URL mal escrita o worker sin desplegar. |
| «El servidor respondió 404 al subir» | La URL incluye una ruta que no existe; debe ser la raíz del worker, sin `/upload`. |
| «El servidor respondió 500 al subir» | El binding no se llama `COVERS` o el id del espacio de nombres está mal. |
| «El servidor respondió 413» | La imagen pasa de 2 MB. |
| Error 1027 en el navegador | Se agotaron las 100 000 peticiones del día del plan gratuito; vuelve a medianoche UTC. |
| Las portadas no aparecen en Discord | El host responde, pero Discord no puede descargar el enlace: comprueba que abrir una URL `/covers/…` en el navegador muestra la imagen. |

## Alternativa sin subir nada

Si ya tienes un servidor web propio, puedes saltarte la subida: la app escribe las carátulas en
una carpeta local y publica `https://tu-sitio/…/<archivo>`.

```json
{ "Artwork": { "Mode": "ExternalUrl", "UploadMode": "None", "ExternalUrlBase": "https://tu-sitio/covers" } }
```

Con `Mode: "ExternalUrl"` la app guarda los archivos en `%LOCALAPPDATA%\UniversalPresence\artwork`
(y en la carpeta `data\artwork` en modo portable) y tú los sincronizas con tu servidor.
