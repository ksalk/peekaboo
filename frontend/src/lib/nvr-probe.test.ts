import { describe, expect, it } from 'vitest';
import { probeSummary } from './nvr-probe';
import type { NvrProbeResult } from './types';

function probe(overrides: Partial<NvrProbeResult> = {}): NvrProbeResult {
  return {
    online: true,
    checkedAt: '2026-11-29T12:00:00Z',
    latencyMs: 12,
    deviceName: 'House NVR',
    model: 'DS-7616NI-K2',
    serialNumber: '123456',
    firmwareVersion: 'V4.30.000',
    deviceType: 'NVR',
    deviceStatus: 'normal',
    error: null,
    ...overrides,
  };
}

describe('probeSummary', () => {
  it('describes the device, model, firmware, and latency', () => {
    expect(probeSummary(probe())).toBe(
      'Connected to House NVR (DS-7616NI-K2, firmware V4.30.000) in 12 ms',
    );
  });

  it('falls back to the model when the device name is missing', () => {
    expect(probeSummary(probe({ deviceName: null }))).toBe(
      'Connected to DS-7616NI-K2 (firmware V4.30.000) in 12 ms',
    );
  });

  it('does not repeat the model when it is also the display name', () => {
    expect(probeSummary(probe({ deviceName: 'DS-7616NI-K2', firmwareVersion: null }))).toBe(
      'Connected to DS-7616NI-K2 in 12 ms',
    );
  });

  it('keeps the device name when the model is missing', () => {
    expect(probeSummary(probe({ model: null }))).toBe(
      'Connected to House NVR (firmware V4.30.000) in 12 ms',
    );
  });

  it('falls back to a generic name and omits a missing latency', () => {
    expect(
      probeSummary(
        probe({
          deviceName: null,
          model: null,
          firmwareVersion: null,
          latencyMs: null,
        }),
      ),
    ).toBe('Connected to the NVR');
  });
});
