export interface User {
  id: string;
  username: string;
  isAdmin: boolean;
  createdAt: string;
}

export interface Nvr {
  id: string;
  name: string;
  baseUrl: string;
  transport: 'rtsp' | 'sdk';
  sdkPort: number;
  timeZone: string;
  createdAt: string;
  updatedAt: string;
}

export interface NvrClock {
  nvrId: string;
  timeZone: string;
  source: 'override' | 'detected' | 'detected-offset' | 'fallback' | string;
  localTime: string;
  offsetMinutes: number;
  error: string | null;
}

export interface NvrProbeResult {
  online: boolean;
  checkedAt: string;
  latencyMs: number | null;
  deviceName: string | null;
  model: string | null;
  serialNumber: string | null;
  firmwareVersion: string | null;
  deviceType: string | null;
  deviceStatus: string | null;
  error: string | null;
}

export interface DiscoveredCamera {
  channelId: number;
  name: string;
  mainStreamId: string;
  subStreamId: string;
  online: boolean | null;
  onlineDetail: string | null;
  ipAddress: string | null;
  model: string | null;
  serialNumber: string | null;
  firmwareVersion: string | null;
  alreadyImported: boolean;
  assumedStreamIds: boolean;
}

export interface CameraDiscoveryResult {
  cameras: DiscoveredCamera[];
  warnings: string[];
}

export interface CameraImportSkip {
  channelId: number;
  reason: string;
}

export interface CameraImportResult {
  created: Camera[];
  skipped: CameraImportSkip[];
}

export type CameraStream = 'main' | 'sub';

export interface Camera {
  id: string;
  nvrId: string;
  nvrName: string;
  name: string;
  mainStreamId: string;
  subStreamId: string;
  createdAt: string;
  updatedAt: string;
}

export interface CameraStreamInfo {
  cameraId: string;
  cameraName: string;
  nvrId: string;
  nvrName: string;
  nvrTransport: Nvr['transport'];
  stream: CameraStream;
  streamId: string;
  channelName: string | null;
  enabled: boolean | null;
  videoCodec: string | null;
  width: number | null;
  height: number | null;
  maxFrameRate: number | null;
  bitrateMode: string | null;
  bitrateKbps: number | null;
  vbrLowerCapKbps: number | null;
  vbrUpperCapKbps: number | null;
  vbrAverageCapKbps: number | null;
  keyFrameIntervalMs: number | null;
  govLength: number | null;
  h264Profile: string | null;
  smartCodecEnabled: boolean | null;
  audioEnabled: boolean | null;
  audioCodec: string | null;
  audioBitRateKbps: number | null;
  audioSamplingRateKHz: number | null;
  fetchedAt: string;
}

export interface RecordingSegment {
  start: string;
  end: string;
  durationSeconds: number;
  codecType: string | null;
  playbackUrl: string;
}

export interface RecordingSearchResult {
  cameraId: string;
  cameraName: string;
  start: string;
  end: string;
  truncated: boolean;
  recordings: RecordingSegment[];
}

export type AlarmTarget = 'human' | 'vehicle' | 'unknown';

export interface AlarmRange {
  cameraId: string;
  cameraName: string;
  nvrId: string;
  nvrName: string;
  channelId: number;
  start: string;
  end: string;
  durationSeconds: number;
  target: AlarmTarget;
  targetLabel: string | null;
  inferredStart: boolean;
  inferredEnd: boolean;
}

export interface AlarmSearchResult {
  start: string;
  end: string;
  truncated: boolean;
  ranges: AlarmRange[];
  errors: AlarmSearchError[];
}

export interface AlarmSearchError {
  nvrId: string;
  nvrName: string;
  message: string;
}
