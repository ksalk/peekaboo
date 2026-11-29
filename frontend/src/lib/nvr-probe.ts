import type { NvrProbeResult } from './types';

export function probeSummary(probe: NvrProbeResult): string {
  const name = probe.deviceName ?? probe.model ?? 'the NVR';
  const details: string[] = [];

  if (probe.model && probe.model !== name) {
    details.push(probe.model);
  }

  if (probe.firmwareVersion) {
    details.push(`firmware ${probe.firmwareVersion}`);
  }

  const detailText = details.length > 0 ? ` (${details.join(', ')})` : '';
  const latencyText = probe.latencyMs === null ? '' : ` in ${probe.latencyMs} ms`;
  return `Connected to ${name}${detailText}${latencyText}`;
}
