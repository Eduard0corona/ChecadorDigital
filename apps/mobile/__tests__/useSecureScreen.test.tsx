import { describe, expect, it, jest } from '@jest/globals';
import { renderHook } from '@testing-library/react-native';
import { usePreventScreenCapture } from 'expo-screen-capture';
import { useSecureScreen } from '../src/useSecureScreen';

jest.mock('expo-screen-capture', () => ({ usePreventScreenCapture: jest.fn() }));

describe('useSecureScreen (SEC-039, SEC-041)', () => {
  it('keeps the screen out of captures while it is mounted', async () => {
    await renderHook(() => {
      useSecureScreen();
    });

    expect(usePreventScreenCapture).toHaveBeenCalledWith('jornada-secure-screen');
  });
});
