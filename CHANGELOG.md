# Changelog

All notable changes are documented here. Versions follow [SemVer](https://semver.org/).
The full release history (including binaries and SHA-256) lives on the
[GitHub Releases page](https://github.com/itsmilespr/UniversalPresence/releases).

## [1.13.3] - 2026-12-21

### Added
- Indicador de repeticiones consecutivas en Discord (`×2`, `×3`…): la actividad incluye el
  número de veces que ha sonado la pista, también cuando la repetición se confirma con un
  envío nuevo de Rich Presence.
- Diagnóstico técnico opcional del contador de reproducciones. Con
  `UNIVERSAL_PRESENCE_PLAYCOUNT_DIAG=1` el registro muestra el recorrido de cada decisión
  (transición, descarte, candidato, envío y resultado) sin títulos, artistas ni rutas. Está
  desactivado por defecto.
- Iconos nuevos de aplicación y de bandeja, con variante adaptada al tema claro/oscuro de
  Windows y a alto contraste; se regeneran al cambiar la preferencia del sistema.

### Fixed
- El contador de reproducciones se quedaba en `×1` cuando el reproductor pasaba por
  detenido al final de la pista y reiniciaba la posición a cero: esa lectura inactiva se
  tomaba como referencia y el reinicio no se reconocía como repetición. Ahora la referencia
  usa la última instantánea contada cuando la actual no está activa.
- Las repeticiones confirmadas podían no llegar a publicarse pese a detectarse bien. La
  pista repetida genera ahora una solicitud de publicación propia, conservando los campos
  de la actividad y las protecciones contra arrastres manuales de la barra.
- El historial de escucha perdía la entrada cuando la sesión sonaba sin título ni artista y
  los metadatos llegaban después. La escucha se recupera dentro de los 30 s siguientes.
- Pausar y reanudar la misma canción ya no registra una escucha duplicada aunque cambien
  ligeramente la duración o los metadatos, y el registro no depende de que Discord publique
  la actividad.
- Un fallo al escribir el historial (disco lleno, archivo bloqueado) queda en el registro con
  límite de frecuencia y sin datos personales, en lugar de silenciarse.

### Changed
- Web del proyecto y guía de desarrollo actualizadas, con los estilos y la animación de
  RESONANCE en archivos propios (`docs/assets/resonance.css`, `docs/assets/resonance.js`).
- El instalador declara la versión 1.13.3.

## [1.13.2] - 2026-12-09

### Added
- Rediseño visual completo y unificado en toda la aplicación (`Tray/ThemePalette.cs`): **Estadísticas**, **Visor de registro**, **Asistente inicial**, **Overlay flotante** (con carátula, barra de progreso y arrastre) y menú de bandeja ahora comparten la misma estética Blurple con soporte completo para **modo oscuro y claro**.
- Rediseño de la web del proyecto (`docs/index.html` y `docs/developers.html`) con selector de idioma **EN / ES**, vista previa interactiva de Discord en vivo, galería de la interfaz, botones de copia en bloques de código y enlaces directos al instalador y versión portable.
- Confirmación real de Discord por `nonce` en `SetActivityAsync` y tests de IPC con servidor de pipe falso (`DiscordIpcClientTests`).
- Comprobación automática en el workflow de release de que el tag coincide con `<Version>` y ejecución de `dotnet test` antes de publicar binarios.

### Changed
- El host propio de portadas (`cover-host/worker.js`) usa **Workers KV** en lugar de R2 (gratis y sin requerir tarjeta en Cloudflare), con comparación de token en tiempo constante, límite de tamaño previo por `Content-Length`, detección por magic bytes y soporte `HEAD` en CORS.
- Eliminado el host por defecto en modo `SelfHosted`: ahora requiere configurar explícitamente tu URL de host.
- `PluginHost.Notify` se ejecuta fuera del bucle principal para que un plugin lento no congele la lectura de SMTC.
- Al conectar con Discord cerrado se enumeran los pipes existentes en lugar de esperar 250 ms por cada uno de los diez posibles.
- Aviso claro en el arranque si DPAPI no puede descifrar secretos guardados en otro equipo o usuario.

### Fixed
- Evitado el bucle de reenvíos infinitos cuando Discord rechaza una actividad con error (`_rejectedKey`) y la falsa aceptación al cancelar/caducar `SetActivityAsync`.
- Comparación SemVer completa de tags beta (`v1.14.0-beta.1` → `beta.2` → `1.14.0`) usando `AssemblyInformationalVersion`.
- Corregida la carrera al leer posición e instante de la barra agrupándolos en `PublishAnchor`.
- Corregidos los colores de texto del Visor de registro en modo oscuro.

## [1.13.1] - 2026-12-09

### Fixed
- «Resincronizar ahora» reintenta los iconos y las portadas que fallaron hace un momento
  (antes solo reenviaba la misma actividad) y avisa en la bandeja cuando Discord acepta el
  envío, o cuando no está conectado.
- «Volver a buscar la portada» pide una imagen distinta de la que ya se ve. Antes el
  catálogo devolvía siempre la misma y el botón parecía no hacer nada; ahora prueba todas
  las fuentes y, si no hay otra, lo dice.

## [1.13.0] - 2026-12-08

### Added
- Ventana de Ajustes rediseñada: navegación lateral, tarjetas con esquinas suaves, cabecera
  con degradado y tema claro/oscuro revisado. El tamaño se ajusta al área de trabajo de la
  pantalla y cada sección se desplaza, así que ningún control queda fuera en portátiles
  pequeños.
- **Icono del sitio** en las sesiones de navegador: la app puede publicar el favicon de la
  página en lugar del logo del navegador (`BrowserIconSource`, por defecto `Website`).
- Botón **Probar servidor** en Portadas: sube una imagen de prueba al host propio y la borra,
  así una URL o un token equivocados se ven al momento.
- Guía paso a paso del host propio de portadas en `cover-host/README.md` (Cloudflare + R2).
- El host acepta `DELETE /covers/<clave>` con token, para retirar una portada concreta.

### Changed
- Detección de navegadores por motor (Chromium y Gecko) en lugar de por lista de marcas: los
  derivados nuevos (Zen, Floorp, LibreWolf, Arc, Whale…) se reconocen sin tocar el código.
- Limpieza de los metadatos de navegador más universal: sufijos y prefijos en varios idiomas,
  campos con formato «Artista • Álbum» y nombres de servicio usados como artista.

### Fixed
- El icono del reproductor ya no desaparece al actualizar: la caché de iconos conserva su
  formato y, si la imagen ya estaba subida, se reutiliza su URL en lugar de exigir una subida
  nueva (que fallaba con el host caído o sin token).
- Guardar Ajustes con el campo del token vacío ya no borra la clave guardada.
- En modo `Application` el icono del programa ya no sustituye al de la aplicación cuando la
  sesión viene de un navegador; los reproductores que no son navegadores mantienen su icono
  con cualquiera de las tres opciones.

## [1.12.0] - 2026-12-08

### Added
- El instalador se compila y se publica con cada release, se instala por usuario (sin pedir
  administrador), cierra la app en marcha antes de reemplazar el `.exe` y está disponible en
  español e inglés. Antes solo existía en el repositorio y su versión se quedaba atrás.
- Build nativo para **Windows ARM64** (`UniversalPresence-arm64.exe`); la app elige el binario
  de su arquitectura al actualizarse.
- **Modo portable**: con un `config.json` junto al `.exe`, perfiles, secretos, cachés, iconos
  e historial se guardan en la subcarpeta `data` dentro de esa carpeta y no se toca `%APPDATA%` ni
  `%LOCALAPPDATA%`.
- La actualización firmada se valida también con `WinVerifyTrust`: además del SHA-256 y la
  cadena del certificado, se comprueba que el contenido no cambió después de firmar.
- Notas de release extraídas de este CHANGELOG en lugar de la lista automática de commits.
- Pruebas para la firma de actualizaciones, las políticas de caducidad de portadas y el
  despertar del publicador (60 en total).

### Changed
- La ventana de Ajustes está traducida al inglés (etiquetas, botones, placeholders y mensajes);
  el inglés es el idioma por defecto de la interfaz.
- El rollback de una actualización se confirma tras un minuto estable (o al cerrar de forma
  ordenada), no al crear la ventana: un fallo a los pocos segundos también vuelve atrás.
- El token del host de portadas se guarda cifrado con DPAPI junto al resto de credenciales,
  nunca en claro en `config.json`. Los valores antiguos se migran solos al guardar.

### Fixed
- La purga del host de portadas recorre todas las páginas del bucket y borra por fecha real
  de subida; antes podía eliminar portadas recientes porque una sola página de claves UUID no
  está ordenada por antigüedad.

## [1.11.1] - 2026-12-08

### Fixed
- La caché de carátulas podía lanzar dos lecturas de la misma miniatura a la vez cuando la
  primera tardaba más que un sondeo: la segunda espera retiraba la entrada compartida y una
  tercera vuelta empezaba otra extracción. Ahora solo la retira la lectura que la creó.
- Una portada que llegaba justo antes de cambiar de canción podía retrasar el cambio hasta
  1,2 s por la ventana de asentamiento. La espera se corta en cuanto llega la pista nueva.
- La caché de iconos de reproductor se guarda de forma atómica: un cierre forzado a mitad de
  guardado ya no puede truncarla y perder todas las URLs de iconos ya subidas.
- `--status` podía leer `status.txt` justo mientras la bandeja lo actualizaba y mostrar una
  línea vacía o a medias. El archivo se reemplaza ahora de forma atómica.
- Desactivar «Guardar historial de escucha» desactivaba también Last.fm. Los scrobbles y
  «escuchando ahora» vuelven a funcionar con el historial local desmarcado.

## [1.11.0] - 2026-12-02

### Added
- Ajustes muestra los reproductores que Windows ha notificado durante la sesión, con una
  casilla para publicarlos o ignorarlos, en lugar de tener que escribir el nombre a mano.
- «Descargar actualizaciones automáticamente» (activado por defecto). Al desmarcarlo la app
  solo avisa de la versión nueva y descarga cuando se pulsa el elemento del menú, útil con
  conexión de datos limitados.
- La actualización descargada se comprueba también con la firma Authenticode: además del
  SHA-256, se exige que el `.exe` lleve un certificado de firma de código que encadene a una
  CA de confianza, y se descarta si esa cadena no valida. El SHA-256 sigue siendo lo que
  demuestra que la descarga coincide con lo publicado; la comprobación del certificado añade
  el emisor, no el contenido (verificarlo exige `WinVerifyTrust`). `RequireSignedUpdates`
  permite exigir que esté firmada. El flujo de release firma el `.exe` en cuanto exista el
  certificado en los Secrets del repositorio.

### Changed
- El ejecutable de un solo archivo se comprime: la descarga pasa de ~163 MB a la mitad, lo
  que se nota en cada actualización.

### Fixed
- El icono del reproductor desaparecía al día siguiente: la comprobación de vida de la
  imagen usaba HEAD y el host propio contestaba 404 a HEAD aunque el archivo existiera, así
  que a las 24 h se daba por borrado y la renovación podía fallar. Ahora se sondea con un
  GET de un byte, que responde igual en todos los hosts, y el host de portadas atiende HEAD
  como GET sin cuerpo.
- `--test --dry-run` guardaba la caché de iconos con el id de Discord vacío, así que la app
  normal rechazaba el archivo al arrancar y volvía a extraer y subir todos los iconos en cada
  inicio (y los perdía si la subida fallaba). Sin id no se toca la caché.
- Al cambiar el idioma o el tema en Ajustes, la ventana se quedaba en blanco o con los textos
  anteriores hasta cerrarla y abrirla: las pestañas reconstruidas vuelven a recibir el tema y
  la cabecera, la pista y los botones se traducen al momento.
- Quitar la presencia no pedía hueco en el límite de Discord, así que el envío podía ser
  rechazado y la canción anterior se quedaba fija. Ahora cuenta como cualquier otro cambio.
- Las carátulas con transparencia (logos, portadas con fondo recortado) salían con fondo
  blanco: el optimizador pintaba un lienzo opaco e igual lo llamaba PNG. Con alfa se conserva
  la transparencia; las fotos siguen recomprimiéndose en JPEG.
- Un reproductor cuyo servidor SMTC contesta «no listo» (por ejemplo Gatefold abierto sin
  sonar, error `0x80070015`) se reintentaba en cada vuelta, con dos excepciones y 60 ms de
  espera por sondeo. Ahora descansa unos segundos, y cualquier aviso de Windows de que la
  sesión cambió lo despierta.
- Si la comprobación de si la miniatura de un navegador es una carátula tardaba más de
  150 ms, se guardaba «no es real» y esa pista se quedaba sin su portada hasta cambiar de
  canción. Ahora se decide en la siguiente vuelta, reutilizando la comprobación en curso.
- Con el host de portadas caído se pagaba un intento —y hasta 30 s de timeout— por cada
  carátula nueva. Tras tres fallos seguidos se deja de intentar un minuto y se usa el host
  alternativo o la cola de reintentos.
- La purga de portadas del host propio nunca borraba nada: listaba el prefijo `covers/` pero
  las claves se guardan sin él, así que el bucket crecía para siempre. Ahora lista el bucket
  y conserva las 1000 imágenes más recientes.
- Una entrada nula en la caché de portadas hacía que se descartara la caché completa, con lo
  que había que volver a subir todas las carátulas. Solo se descarta esa entrada.

## [1.10.0] - 2026-11-30

### Added
- Detección universal en navegadores: «Artista - Canción (Official Video)» se separa en
  artista y canción, se limpian los sufijos promocionales y los canales «…VEVO» o
  «… - Topic» se reducen al nombre del artista. La portada del catálogo acierta aunque el
  navegador solo publique el nombre del canal.
- La duración que el reproductor no informa (0:00, habitual en algunas webs) se completa
  con la del catálogo cuando la pista coincide, así la barra de progreso aparece.
- Apps de podcasts: se detectan y se saltan los catálogos de música, que devolvían la
  portada de una canción con el mismo nombre; se usa la imagen real del programa.
- Más reproductores reconocidos por nombre (Clementine, Dopamine, Feishin, Finamp,
  Fladder, Plexamp, Sonixd, Sonora, Salt Player, eSound, KuGou, QQ Music, IDAGIO…).

### Changed
- Las portadas de un host permanente (modo `SelfHosted` o Imgur) ya no se vuelven a subir
  cada 60 h; solo se revalidan. Las de Litterbox siguen renovándose antes de sus 72 h.
- Ritmo suave de actualizaciones: la barra y el latido no superan 2 envíos cada 5 s
  (`SoftSendLimitPerFiveSeconds`), además del límite de Discord. El cambio de canción no
  espera por este tope.
- La búsqueda de portada puntúa todos los candidatos y usa el álbum para desempatar entre
  estudio, single y directo; sin artista exige coincidencia de álbum y no busca solo por
  título.
- Dos sesiones del mismo reproductor se reducen a una (la que suena y, en empate, la más
  reciente), evitando parpadeos y envíos duplicados.
- Los campos de Discord se ajustan al mínimo de 2 caracteres, el recorte no parte emojis y
  una URL de imagen demasiado larga se omite en lugar de enviarse mal formada.

### Fixed
- Una configuración ilegible se copia como `config.json.corrupt-<fecha>` antes de arrancar
  con valores por defecto, en lugar de perderse.

## [1.9.1] - 2026-11-30

### Fixed
- La presencia se quedaba congelada cuando llegaba una publicación nueva mientras la
  anterior esperaba hueco en el límite de envíos de Discord: la espera se reiniciaba y
  la canción no se actualizaba. Ahora solo se cancela el envío en curso si la canción es
  distinta; si es la misma (portada, icono, barra, reanclaje) la espera no se reinicia.
- El nombre del reproductor aparecía como «Gatefold.Player»; ahora se normaliza a
  «Gatefold» en todas las vías de resolución, respetando los overrides del usuario.

## [1.9.0] - 2026-11-29

### Fixed
- La presencia se quedaba con la canción anterior durante muchos segundos después de cambiar
  de pista. Cada canción generaba 3–4 envíos casi seguidos (título, portada del catálogo,
  portada del host propio e icono) y Discord solo acepta 5 cada 20 s, así que el siguiente
  cambio tenía que esperar a que caducara uno de esos envíos: hay casos medidos de 11 s sin
  actualizarse. Ahora la portada y el icono que llegan para una canción ya publicada se
  agrupan en un solo envío y no gastan el cupo reservado al cambio de canción.
- Si Discord dejaba de leer su pipe (cliente colgado, cerrando o actualizando), el envío podía
  esperar indefinidamente y congelar la presencia hasta reiniciar la app. Cada envío tiene
  ahora un límite de 3 s; al vencer se descarta la conexión y se reconecta sola.
- Tras reiniciarse Discord, la reconexión podía tardar hasta 30 s. El reintento tiene un tope
  de 10 s, así que la presencia vuelve enseguida.

## [1.8.9] - 2026-11-28

### Fixed
- El contador de repeticiones («×2», «×3»…) no aparecía casi nunca: cuando el reproductor
  repetía la canción al terminar, Windows avisaba de un salto de posición y el motor lo
  tomaba por un arrastre de la barra hacia el principio, que a propósito no cuenta. Ahora ese
  salto cuenta como repetición cuando la pista ya había llegado al final (últimos 5 s), y solo
  se sigue descartando el arrastre de verdad a mitad de canción.

## [1.8.8] - 2026-11-26

### Fixed
- Firefox nunca se reconocía: Windows le asigna el hash del acceso directo
  (`308046B0AF4A39CB`) como identificador de su sesión de medios, así que el nombre del
  reproductor era ese hash y no se podía extraer ningún icono. La identidad se lee ahora
  del registro (`Software\Classes\AppUserModelId`: nombre e `IconUri`) y, para Firefox y sus
  derivados, de `Software\Mozilla\*\TaskBarIDs`, que apunta al `firefox.exe` real. Con el
  ejecutable resuelto vuelven el nombre («Firefox»), su icono y la carátula del catálogo.
- La lista `IgnoredPlayers` incluía `firefox` pero no lo filtraba: el identificador opaco
  no contenía la palabra. Al resolver la identidad, la lista vuelve a funcionar como se
  espera.
- Firefox, Waterfox, LibreWolf, Floorp y compañía se reconocen como navegadores, así que su
  miniatura se trata como la del resto de navegadores: se conserva si es una carátula real
  (>= 200 px) y, si no, se busca la portada en el catálogo.

### Changed
- La lista de reproductores ignorados por defecto incluye los navegadores derivados de
  Firefox, que antes se colaban como si fueran reproductores nativos.

## [1.8.7] - 2026-11-26

### Fixed
- Windows rewrites the media session position timestamp on every update, so the metadata
  cache (cover included) was being thrown away almost once per second and the 200 KB
  thumbnail was read again from the player each time. Only a real track change, a duration
  change, a backwards jump or a safety TTL invalidates it now.
- A player that recreates its media session (track change, restart, resume from sleep) left
  the previous session object subscribed and retained, and the new one was never picked up.
  The old one is released and the new one watched, so events keep arriving.
- Deezer's quota answer is recognised in one place for both covers and guest artists: a
  paused catalogue is no longer cached as "this track has no artist".
- Listening history no longer keeps lines whose date cannot be parsed, which made the file
  impossible to trim.

### Changed
- Last.fm scrobbles follow the service rule (half the track or 4 minutes) and no longer
  count a skip as a full play; the "now playing" update is still sent on start.
- The engine is split into partial files by topic (publishing, artwork, track state,
  history, runtime) to make each part readable on its own.

## [1.8.6] - 2026-11-26

### Fixed
- A failed timeline read (player switching session, resume from sleep) no longer publishes
  position 0:00. The last known position of the same track is kept and projected, so the
  Discord bar stops flickering back to the start and no longer wastes an update.
- Clearing the presence is retried when Discord rejects it instead of being reported as sent.
- Connecting to Discord no longer republishes the activity that is already in flight.
- Cover URLs, the upload queue and the listening history are written atomically: a forced
  close can no longer leave a truncated cache that forced every cover to be uploaded again.
- The metadata cache also invalidates when the position moves backwards more than 2 s, which
  covers repeats of tracks with the same duration that never emit MediaPropertiesChanged.

### Changed
- Discord's rate limit is now prioritised by what changes. Content updates (track, artist,
  cover, player) may use all five slots per 20 s; progress-only resyncs and the heartbeat
  reserve two slots, so a track change never waits behind a bar resync.
- The artwork URL is part of the content key: a cover that arrives or is renewed is published
  as a visible change with content priority.
- Periodic bar resync tolerance is 400 ms, as documented (it was 1 s in practice).
- The transient metadata gap at a track change is covered for 1 s instead of 300 ms.
- The metadata cache lives 15 s instead of 30 s, and the SMTC timeline is read once per
  session and poll instead of twice.
- Default poll interval is 1500 ms; SMTC events still wake the loop instantly.

### Performance
- The listening history no longer parses the whole file on every track change; it is trimmed
  only when the entry count crosses the maximum plus a margin, or once a day.
- The retry queue pauses while the current track's cover is being uploaded, so the visible
  cover never waits behind pending ones.
- Cover optimisation skips the PNG encode unless the source can carry transparency.

## [1.8.5] - 2026-11-25

### Changed
- Memory watchdog now runs every 5 s with an 80 MB threshold (was 30 s / 90 MB),
  keeping the private-memory peak near 90 MB instead of 200 MB+.
- SMTC caches live longer (snapshot 10 s, metadata 30 s, playback 5 s, timeline 3 s);
  invalidation is driven by SMTC events, so freshness is unaffected.
- Polling drops to every 2 s while paused or with no active session.
- "Ignored by IgnoredPlayers" is logged once per AUMID instead of every poll.

### Fixed
- Spotify reports only the main artist in SMTC; the presence now completes the artist
  line with Deezer's full track credits (main + featured) when the catalog match is
  unambiguous. If there is no match, the original artist is kept.

### Performance
- Measured private memory 39–101 MB (peak ~92–101 MB) and a track change confirmed
  in Discord in ~98 ms.

## [1.8.4] - 2026-11-20

### Progress bar
- Automatic resync every 5 s: compares the published bar with the real position and
  re-sends timestamps if it drifted more than 400 ms (`ResyncEverySeconds`; 0 disables).
- Instant seeks: dragging or jumping inside the same track is detected through the SMTC
  timeline event and re-published immediately.
- A new track is published at once; if Discord does not confirm it, it retries on its own
  after 2 s.
- Dragging to the start no longer counts as a repeat (×2).

### Covers
- An upload failure is remembered for 60 s instead of 10 minutes.
- Thumbnail read failures are retried after 45 s instead of being memoized.
- Pending uploads are retried at the start of each track and every 2 minutes.
- The current track's cover takes priority over older uploads.
- Changing host/token clears cached failures and retries immediately.

### Install
- Download `UniversalPresence.exe`, close the app if it is running, and run it. SmartScreen
  may warn because the binary is unsigned.

## [1.8.2] and earlier

See the [GitHub Releases page](https://github.com/itsmilespr/UniversalPresence/releases)
for notes and binaries for v1.4.1 through v1.8.2.
