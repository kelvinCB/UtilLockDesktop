// Shows the camera, finds the body points with MediaPipe and sends only those numbers to the app.
// Nothing here stores a picture, and the app refuses every request that leaves this folder.
import { FilesetResolver, PoseLandmarker } from './vendor/mediapipe/vision_bundle.mjs';

// The counter was tuned on the phone at around this pace; more frames would change how it behaves.
const FRAME_MS = 80;
const RETRY_MS = 2000;
const MODEL = 'vendor/model/pose_landmarker_full.task';
const EDGES = [[11, 12], [11, 13], [13, 15], [12, 14], [14, 16], [11, 23], [12, 24],
  [23, 24], [23, 25], [24, 26], [25, 27], [26, 28]];

const host = window.chrome.webview;
const video = document.getElementById('video');
const canvas = document.getElementById('skeleton');
const pen = canvas.getContext('2d');

let landmarker = null;
let stream = null;
let deviceId = null;
let cameras = [];
let lastVideoTime = -1;
let highlight = false;
let opening = false;

const post = message => host.postMessage(message);
const status = (state, detail = '') =>
  post({ type: 'status', state, detail, cameras: cameras.length, label: stream?.getVideoTracks()[0]?.label ?? '' });

// The detector runs on the processor on purpose. On the graphics card its first analysis takes about
// 4 s while the card prepares its programs, with the person already on screen and the alarm ringing.
// On the processor it takes a quarter of a second, and about 40 ms per frame afterwards.
async function createLandmarker() {
  const files = await FilesetResolver.forVisionTasks('vendor/mediapipe/wasm');
  landmarker = await PoseLandmarker.createFromOptions(files, {
    baseOptions: { modelAssetPath: MODEL, delegate: 'CPU' },
    runningMode: 'VIDEO',
    numPoses: 1,
  });
}

function closeCamera() {
  stream?.getTracks().forEach(track => track.stop());
  stream = null;
  video.srcObject = null;
  pen.clearRect(0, 0, canvas.width, canvas.height);
}

async function openCamera() {
  if (opening) return;
  opening = true;
  closeCamera();
  try {
    const size = { width: { ideal: 1280 }, height: { ideal: 720 } };
    stream = await navigator.mediaDevices.getUserMedia({
      audio: false,
      video: deviceId ? { ...size, deviceId: { exact: deviceId } } : size,
    });
    const [track] = stream.getVideoTracks();
    deviceId = track.getSettings().deviceId ?? deviceId;
    // The phone can disconnect at any moment.
    track.onended = () => { closeCamera(); status('nocamera'); };
    video.srcObject = stream;
    await video.play();
    await listCameras();
    // The first analysis is the slowest one: do it before "ready", outside the countdown.
    landmarker.detectForVideo(video, performance.now());
    status('ready', 'CPU');
  } catch (error) {
    closeCamera();
    deviceId = null;
    const state = { NotFoundError: 'nocamera', OverconstrainedError: 'nocamera', NotAllowedError: 'denied',
      NotReadableError: 'busy' }[error.name] ?? 'error';
    status(state, `${error.name}: ${error.message}`);
  } finally {
    opening = false;
  }
}

async function listCameras() {
  const devices = await navigator.mediaDevices.enumerateDevices();
  cameras = devices.filter(device => device.kind === 'videoinput');
}

async function nextCamera() {
  await listCameras();
  if (cameras.length < 2) return;
  const current = cameras.findIndex(camera => camera.deviceId === deviceId);
  deviceId = cameras[(current + 1) % cameras.length].deviceId;
  await openCamera();
}

function draw(points) {
  if (canvas.width !== video.videoWidth || canvas.height !== video.videoHeight) {
    canvas.width = video.videoWidth;
    canvas.height = video.videoHeight;
  }
  pen.clearRect(0, 0, canvas.width, canvas.height);
  if (!points) return;
  const color = highlight ? '#52e3ff' : '#ff9a1f';
  const stroke = Math.max(4, Math.min(canvas.width, canvas.height) / 90);
  const seen = index => (points[index].visibility ?? 0) >= 0.4;
  const at = index => [points[index].x * canvas.width, points[index].y * canvas.height];
  const joints = new Set();
  pen.lineCap = 'round';
  pen.lineWidth = stroke;
  pen.strokeStyle = color;
  for (const [a, b] of EDGES) {
    if (!seen(a) || !seen(b)) continue;
    pen.beginPath();
    pen.moveTo(...at(a));
    pen.lineTo(...at(b));
    pen.stroke();
    joints.add(a).add(b);
  }
  for (const joint of joints) {
    for (const [fill, radius] of [['#ffffff', stroke * 1.1], [color, stroke * 0.6]]) {
      pen.fillStyle = fill;
      pen.beginPath();
      pen.arc(...at(joint), radius, 0, Math.PI * 2);
      pen.fill();
    }
  }
}

// A frozen or missing picture sends nothing, so the app sees nobody and the alarm sounds.
async function analyze() {
  if (!stream || video.readyState < 2 || video.currentTime === lastVideoTime) return;
  lastVideoTime = video.currentTime;
  let points;
  try {
    points = landmarker.detectForVideo(video, performance.now()).landmarks[0];
  } catch (error) {
    return status('error', String(error));
  }
  draw(points);
  post({
    type: 'frame',
    w: video.videoWidth,
    h: video.videoHeight,
    points: points ? points.flatMap(p => [p.x, p.y, p.visibility ?? 0]) : [],
  });
}

async function loop() {
  const started = performance.now();
  try {
    if (landmarker) await analyze();
  } catch (error) {
    status('error', String(error));
  }
  setTimeout(loop, Math.max(0, FRAME_MS - (performance.now() - started)));
}

function show({ highlight: deep, overlay }) {
  highlight = deep;
  const panel = document.getElementById('overlay');
  panel.hidden = !overlay;
  if (!overlay) return;
  for (const part of ['title', 'text', 'big'])
    document.getElementById(`overlay-${part}`).textContent = overlay[part] ?? '';
}

host.addEventListener('message', ({ data }) => {
  if (data.type === 'hud') show(data);
  else if (data.type === 'nextCamera') nextCamera();
});

async function start() {
  status('loading');
  try {
    await createLandmarker();
  } catch (error) {
    status('error', `No se pudo cargar el detector: ${error}`);
    return;
  }
  await openCamera();
  // Keeps looking for the phone until it is connected.
  setInterval(() => { if (!stream) openCamera(); }, RETRY_MS);
  navigator.mediaDevices.addEventListener('devicechange', () => { if (!stream) openCamera(); else listCameras(); });
  loop();
}

start();
