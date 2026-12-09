// Host propio de portadas. Discord solo muestra imágenes por una URL HTTPS pública, así que
// la app sube aquí la carátula y publica la URL devuelta.
// Rutas: POST /upload (con token), GET|HEAD /covers/<clave>, DELETE /covers/<clave> (con token).
//
// Guarda en Workers KV, que en el plan gratuito de Cloudflare no pide tarjeta y no factura:
// al pasar los límites las peticiones fallan. Esos límites son 1 GB de almacenamiento,
// 100 000 lecturas y 1000 escrituras al día. El worker se queda muy por debajo: 300 portadas
// de 2 MB como máximo son 600 MB, y una subida gasta 1 escritura (más 1 por cada purga).

const MAX_BYTES = 2 * 1024 * 1024;
const MAX_COVERS = 300;

/** Compara el token sin filtrar por el tiempo cuántos caracteres coinciden. */
function sameToken(given, expected) {
  if (typeof given !== "string" || typeof expected !== "string") return false;
  if (!given || !expected || given.length !== expected.length) return false;

  let diff = 0;
  for (let i = 0; i < given.length; i++) {
    diff |= given.charCodeAt(i) ^ expected.charCodeAt(i);
  }

  return diff === 0;
}

function authorized(request, env) {
  return sameToken(request.headers.get("X-Upload-Token"), env.UPLOAD_TOKEN);
}

/** Clave de /covers/<clave>, o null si no es válida. decodeURIComponent lanza con "%" suelto. */
function coverKey(pathname) {
  try {
    const key = decodeURIComponent(pathname.slice("/covers/".length));
    return key && !key.includes("..") && !key.includes("/") ? key : null;
  } catch {
    return null;
  }
}

/**
 * Tipo real de la imagen por sus primeros bytes. El Content-Type que declara el cliente no
 * se usa: se guarda y se sirve lo que dicen los magic bytes.
 */
function detectImageType(bytes) {
  if (bytes.length >= 3 && bytes[0] === 0xff && bytes[1] === 0xd8 && bytes[2] === 0xff) {
    return "image/jpeg";
  }
  if (bytes.length >= 8 && bytes[0] === 0x89 && bytes[1] === 0x50 && bytes[2] === 0x4e && bytes[3] === 0x47) {
    return "image/png";
  }
  if (bytes.length >= 6 && bytes[0] === 0x47 && bytes[1] === 0x49 && bytes[2] === 0x46) {
    return "image/gif";
  }
  if (
    bytes.length >= 12 &&
    bytes[0] === 0x52 && bytes[1] === 0x49 && bytes[2] === 0x46 && bytes[3] === 0x46 &&
    bytes[8] === 0x57 && bytes[9] === 0x45 && bytes[10] === 0x42 && bytes[11] === 0x50
  ) {
    return "image/webp";
  }

  return null;
}

const EXTENSION = {
  "image/jpeg": "jpg",
  "image/png": "png",
  "image/gif": "gif",
  "image/webp": "webp",
};

/**
 * Conserva las MAX_COVERS más recientes. La clave empieza por la fecha de subida en
 * milisegundos, así que el orden alfabético es el orden de llegada.
 */
async function purgeOldest(env) {
  const names = [];
  let cursor;

  do {
    const page = await env.COVERS.list({ limit: 1000, ...(cursor ? { cursor } : {}) });
    names.push(...page.keys.map((entry) => entry.name));
    cursor = page.list_complete ? undefined : page.cursor;
  } while (cursor);

  if (names.length <= MAX_COVERS) {
    return;
  }

  names.sort();
  const excess = names.slice(0, names.length - MAX_COVERS);
  await Promise.all(excess.map((name) => env.COVERS.delete(name)));
  console.log(`Purgadas ${excess.length} portada(s) antiguas; quedan ${names.length - excess.length}.`);
}

export default {
  async fetch(request, env) {
    const url = new URL(request.url);

    // HEAD se atiende igual que GET pero sin cuerpo: la app comprueba con HEAD si una
    // imagen sigue viva, y contestar 404 a HEAD la daba por borrada aunque existiera.
    if ((request.method === "GET" || request.method === "HEAD") && url.pathname.startsWith("/covers/")) {
      const key = coverKey(url.pathname);
      if (!key) {
        return new Response("Not found", { status: 404 });
      }

      const stored = await env.COVERS.getWithMetadata(key, { type: "arrayBuffer" });
      if (!stored || !stored.value) {
        return new Response("Not found", { status: 404 });
      }

      const headers = new Headers();
      headers.set("Content-Type", stored.metadata?.type || "application/octet-stream");
      headers.set("Cache-Control", "public, max-age=31536000, immutable");
      headers.set("Access-Control-Allow-Origin", "*");
      return new Response(request.method === "HEAD" ? null : stored.value, { headers });
    }

    if (request.method === "DELETE" && url.pathname.startsWith("/covers/")) {
      if (!authorized(request, env)) {
        return new Response("Unauthorized", { status: 401 });
      }

      const key = coverKey(url.pathname);
      if (!key) {
        return new Response("Not found", { status: 404 });
      }

      // Borrado puntual (lo usa la prueba de conexión de la app para no dejar imágenes
      // sueltas). La purga automática sigue siendo la que mantiene la cuota acotada.
      await env.COVERS.delete(key);
      return new Response(null, { status: 204 });
    }

    if (request.method === "POST" && url.pathname === "/upload") {
      if (!authorized(request, env)) {
        return new Response("Unauthorized", { status: 401 });
      }

      // Si el cliente declara el tamaño, se corta antes de reservar memoria para el cuerpo.
      const declaredLength = Number(request.headers.get("content-length") || 0);
      if (declaredLength > MAX_BYTES) {
        return new Response("File too large", { status: 413 });
      }

      const declaredType = (request.headers.get("content-type") || "").split(";")[0].trim().toLowerCase();
      let body;

      if (declaredType.startsWith("image/")) {
        // Cuerpo binario directo: la app de escritorio envía los bytes de la carátula.
        body = await request.arrayBuffer();
      } else {
        let form;
        try {
          form = await request.formData();
        } catch {
          return new Response("Invalid form data", { status: 400 });
        }

        const file = form.get("file");
        if (!file || typeof file === "string") {
          return new Response("Missing file", { status: 400 });
        }

        body = await file.arrayBuffer();
      }

      if (body.byteLength === 0 || body.byteLength > MAX_BYTES) {
        return new Response("File too large", { status: 413 });
      }

      // El tipo y la extensión salen de los magic bytes, no de lo que declare el cliente.
      const type = detectImageType(new Uint8Array(body));
      if (!type) {
        return new Response("Invalid image", { status: 415 });
      }

      const key = `${Date.now()}-${crypto.randomUUID()}.${EXTENSION[type]}`;
      await env.COVERS.put(key, body, { metadata: { type } });

      try {
        await purgeOldest(env);
      } catch {}

      return Response.json({ url: `${url.origin}/covers/${key}` });
    }

    if (request.method === "OPTIONS") {
      return new Response(null, {
        headers: {
          "Access-Control-Allow-Origin": "*",
          "Access-Control-Allow-Methods": "GET, HEAD, POST, DELETE, OPTIONS",
          "Access-Control-Allow-Headers": "X-Upload-Token, Content-Type",
        },
      });
    }

    return new Response("Not found", { status: 404 });
  },
};
