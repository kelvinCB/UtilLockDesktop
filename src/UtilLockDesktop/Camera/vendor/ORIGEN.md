# Archivos de terceros

Copiados sin cambios. Para actualizarlos, descarga la versión nueva del mismo sitio.

| Archivo | Origen | SHA-256 |
| --- | --- | --- |
| `mediapipe/vision_bundle.mjs`, `mediapipe/wasm/*`, `mediapipe/LICENSE`, `mediapipe/NOTICE` | npm `@mediapipe/tasks-vision` 1.4.0 (Apache-2.0); la suma es la del paquete `.tgz` | `90c7f13f997d961821da79409f9bfa4c943641e5786d2142da26970a74adfae1` |
| `model/pose_landmarker_full.task` | https://storage.googleapis.com/mediapipe-models/pose_landmarker/pose_landmarker_full/float16/latest/pose_landmarker_full.task (Apache-2.0) | `4eaa5eb7a98365221087693fcc286334cf0858e2eb6e15b506aa4a7ecdcec4ad` |

`Microsoft.Web.WebView2` 1.0.4402.50 no está aquí: lo trae NuGet al compilar.

MediaPipe intenta enviar métricas de uso a Google. La app lo impide: la página de cámara no puede
salir de esta carpeta (ver `Platform/CameraFeed.cs`).
