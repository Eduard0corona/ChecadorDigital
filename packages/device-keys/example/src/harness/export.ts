import * as Clipboard from 'expo-clipboard';
import * as Sharing from 'expo-sharing';
import { Platform } from 'react-native';

export async function copyToClipboard(text: string): Promise<void> {
  await Clipboard.setStringAsync(text);
}

/**
 * Opens the system share sheet for a file of the document directory (AirDrop, Drive, e-mail to yourself, ...).
 * On iOS neither `mimeType` nor `UTI` is passed: both can append an extension to the name, and the exported vector file
 * must keep EXACTLY the name `device-<platform>-<model>-<yyyymmdd>.json` that the tests discover.
 */
export async function shareFile(uri: string, title: string): Promise<void> {
  if (!(await Sharing.isAvailableAsync())) {
    throw new Error('The share sheet is not available on this device');
  }
  await Sharing.shareAsync(
    uri,
    Platform.OS === 'android' ? { mimeType: 'application/json', dialogTitle: title } : {},
  );
}
