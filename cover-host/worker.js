export default {
  async fetch(request, env) {
    const url = new URL(request.url);

    // HEAD se atiende igual que GET pero sin cuerpo: la app comprueba con HEAD si una
    // imagen sigue viva, y contestar 404 a HEAD la daba por borrada aunque existiera.
    if ((request.method === "GET" || request.method === "HEAD") && url.pathname.startsWith("/covers/")) {
      const key = decodeURIComponent(url.pathname.slice("/covers/".length));
      if (!key || key.includes("..")) {
        return new Response("Not found", { status: 404 });
      }

      const object = await env.FILES.get(key);
      if (!object) {
        return new Response("Not found", { status: 404 });
      }

      const headers = new Headers();
      object.writeHttpMetadata(headers);
      headers.set("Cache-Control", "public, max-age=31536000, immutable");
      headers.set("Access-Control-Allow-Origin", "*");
      return new Response(request.method === "HEAD" ? null : object.body, { headers });
    }

    if (request.method === "DELETE" && url.pathname.startsWith("/covers/")) {
      const token = request.headers.get("X-Upload-Token");
      if (!env.UPLOAD_TOKEN || !token || token !== env.UPLOAD_TOKEN) {
        return new Response("Unauthorized", { status: 401 });
      }

      const key = decodeURIComponent(url.pathname.slice("/covers/".length));
      if (!key || key.includes("..")) {
        return new Response("Not found", { status: 404 });
      }

      // Borrado puntual (lo usa la prueba de conexión de la app para no dejar imágenes
      // sueltas). La purga automática sigue siendo la que mantiene el bucket acotado.
      await env.FILES.delete(key);
      return new Response(null, { status: 204 });
    }

    if (request.method === "POST" && url.pathname === "/upload") {
      const token = request.headers.get("X-Upload-Token");
      if (!env.UPLOAD_TOKEN || !token || token !== env.UPLOAD_TOKEN) {
        return new Response("Unauthorized", { status: 401 });
      }

      const declaredType = (request.headers.get("content-type") || "").split(";")[0].trim();
      let body;
      let type;

      if (declaredType.startsWith("image/")) {
        // Raw image body: the desktop app sends the cover bytes directly.
        type = declaredType;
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

        type = file.type || "image/jpeg";
        body = await file.arrayBuffer();
      }

      if (!type.startsWith("image/")) {
        return new Response("Not an image", { status: 415 });
      }

      if (body.byteLength === 0 || body.byteLength > 10 * 1024 * 1024) {
        return new Response("File too large", { status: 413 });
      }

      // Validación por magic bytes, no solo por Content-Type.
      const bytes = new Uint8Array(body);
      const magicOk =
        (bytes.length >= 3 && bytes[0] === 0xff && bytes[1] === 0xd8 && bytes[2] === 0xff) || // JPEG
        (bytes.length >= 8 && bytes[0] === 0x89 && bytes[1] === 0x50 && bytes[2] === 0x4e && bytes[3] === 0x47) || // PNG
        (bytes.length >= 6 && bytes[0] === 0x47 && bytes[1] === 0x49 && bytes[2] === 0x46) || // GIF
        (bytes.length >= 12 && bytes[0] === 0x52 && bytes[1] === 0x49 && bytes[2] === 0x46 && bytes[3] === 0x46 && bytes[8] === 0x57 && bytes[9] === 0x45 && bytes[10] === 0x42 && bytes[11] === 0x50); // WEBP
      if (!magicOk) {
        return new Response("Invalid image", { status: 415 });
      }

      const extension =
        type.includes("png") ? "png" :
        type.includes("webp") ? "webp" :
        type.includes("gif") ? "gif" : "jpg";

      const key = `${crypto.randomUUID()}.${extension}`;
      await env.FILES.put(key, body, {
        httpMetadata: { contentType: type },
      });

      try {
        // Purga por fecha real, no por el orden de una sola página. Las claves son UUID,
        // así que una página de 1000 no está ordenada por antigüedad y borrar sus
        // "primeras" podía eliminar portadas recién subidas. Se recorren todas las
        // páginas (el listado de R2 tiene un tope de 1000 por llamada) y se conservan
        // las 1000 más recientes. Solo hay varias páginas cuando el bucket supera las
        // 1000, y tras cada purga baja de ese umbral, así que el coste es esporádico.
        const MAX_COVERS = 1000;
        const objects = [];
        let cursor;

        do {
          const page = await env.FILES.list({
            limit: 1000,
            ...(cursor ? { cursor } : {}),
          });

          objects.push(...page.objects);
          cursor = page.truncated ? page.cursor : undefined;

          // Tope de seguridad: 10 000 objetos por purga.
          if (objects.length >= 10000) break;
        } while (cursor);

        if (objects.length > MAX_COVERS) {
          const excess = Math.min(100, objects.length - MAX_COVERS);
          const oldest = objects
            .sort((a, b) => (a.uploaded?.getTime?.() ?? 0) - (b.uploaded?.getTime?.() ?? 0))
            .slice(0, excess);

          await Promise.all(oldest.map((o) => env.FILES.delete(o.key)));
          console.log(`Purgadas ${oldest.length} portada(s) antiguas; quedan ${objects.length - oldest.length}.`);
        }
      } catch {}

      return Response.json({ url: `${url.origin}/covers/${key}` });
    }

    if (request.method === "OPTIONS") {
      return new Response(null, {
        headers: {
          "Access-Control-Allow-Origin": "*",
          "Access-Control-Allow-Methods": "GET, POST, DELETE, OPTIONS",
          "Access-Control-Allow-Headers": "X-Upload-Token, Content-Type",
        },
      });
    }

    return new Response("Not found", { status: 404 });
  },
};
