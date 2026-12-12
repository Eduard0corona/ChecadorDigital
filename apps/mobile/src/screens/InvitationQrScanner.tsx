import { CameraView, useCameraPermissions, type BarcodeScanningResult } from 'expo-camera';
import { useEffect, useRef, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { AppState, Linking, StyleSheet, View } from 'react-native';
import { Button, HelperText, Text } from 'react-native-paper';
import { parseInvitationQr, type InvitationCode } from '../auth/activation';

/**
 * UX-001 "Escanear código impreso" (BLK-F1-009 part 9j-2): the QR of the printed sheet (`JACT1:{code}:{employeeNumber}`, 9c) read with the
 * scanner of the system. The camera is asked for here, after saying what for (09 F-01: permissions in context), and only shows while this
 * screen does; nothing is photographed or kept. Without the permission, the person types the code: the camera is never a barrier.
 */
export function InvitationQrScanner({
  onScanned,
  onCancel,
}: {
  onScanned: (invitation: InvitationCode) => void;
  onCancel: () => void;
}) {
  const { t } = useTranslation();
  const [permission, requestPermission, getPermission] = useCameraPermissions();
  const [foreign, setForeign] = useState(false);
  // The scanner reports the same QR many times a second: only the first sheet counts.
  const done = useRef(false);

  // Back from the settings of the system, where the person may have turned the camera on.
  useEffect(() => {
    const subscription = AppState.addEventListener('change', (state) => {
      if (state === 'active') {
        void getPermission();
      }
    });
    return () => {
      subscription.remove();
    };
  }, [getPermission]);

  const scanned = ({ data }: BarcodeScanningResult) => {
    if (done.current) {
      return;
    }

    const invitation = parseInvitationQr(data);
    if (invitation === null) {
      setForeign(true);
      return;
    }

    done.current = true;
    onScanned(invitation);
  };

  const typeCode = (
    <Button mode="text" onPress={onCancel}>
      {t(($) => $.mobile.activation.typeCode)}
    </Button>
  );

  // Still asking the system what the person said before.
  if (permission === null) {
    return typeCode;
  }

  if (!permission.granted) {
    return (
      <>
        <Text variant="bodyLarge">
          {permission.canAskAgain
            ? t(($) => $.mobile.activation.cameraWhy)
            : t(($) => $.mobile.activation.cameraDenied)}
        </Text>
        {permission.canAskAgain ? (
          <Button
            mode="contained"
            onPress={() => {
              void requestPermission();
            }}
          >
            {t(($) => $.mobile.activation.allowCamera)}
          </Button>
        ) : (
          <Button
            mode="contained"
            onPress={() => {
              void Linking.openSettings();
            }}
          >
            {t(($) => $.mobile.activation.openSettings)}
          </Button>
        )}
        {typeCode}
      </>
    );
  }

  return (
    <>
      <Text variant="bodyLarge">{t(($) => $.mobile.activation.scanHint)}</Text>
      <View style={styles.frame}>
        <CameraView
          accessibilityLabel={t(($) => $.mobile.activation.camera)}
          barcodeScannerSettings={{ barcodeTypes: ['qr'] }}
          facing="back"
          onBarcodeScanned={scanned}
          style={StyleSheet.absoluteFill}
        />
      </View>
      {foreign && (
        <HelperText accessibilityLiveRegion="polite" type="error" visible>
          {t(($) => $.mobile.activation.notInvitationQr)}
        </HelperText>
      )}
      {typeCode}
    </>
  );
}

const styles = StyleSheet.create({
  frame: { aspectRatio: 1, borderRadius: 16, overflow: 'hidden', width: '100%' },
});
