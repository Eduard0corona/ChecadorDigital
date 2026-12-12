import { useMeGetSession } from '@jornada/api-client';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { ActivityIndicator, Button, Text } from 'react-native-paper';
import type { Session } from '../auth/session';
import { Screen } from './Screen';

/**
 * The start of a signed-in person: `GET /me/session` with the Bearer token of the phone proves the whole path (identity host, refresh, API), and the
 * sign-out ends the session here and at the identity host. The punch arrives with BLK-F1-012.
 */
export function HomeScreen({ session }: { session: Session }) {
  const { t } = useTranslation();
  const me = useMeGetSession();
  const [signingOut, setSigningOut] = useState(false);

  const signOut = () => {
    setSigningOut(true);
    void session.signOut().finally(() => {
      setSigningOut(false);
    });
  };

  return (
    <Screen>
      <Text accessibilityRole="header" variant="headlineMedium">
        {t(($) => $.app.name)}
      </Text>
      {me.isPending ? (
        <ActivityIndicator accessibilityLabel={t(($) => $.app.loadingSession)} />
      ) : me.isError ? (
        <>
          <Text accessibilityRole="alert" variant="bodyLarge">
            {t(($) => $.mobile.home.sessionError)}
          </Text>
          {me.error.supportCode !== null && (
            <Text variant="bodySmall">
              {t(($) => $.state.error.supportCode, { code: me.error.supportCode })}
            </Text>
          )}
          <Button
            mode="outlined"
            onPress={() => {
              void me.refetch();
            }}
          >
            {t(($) => $.state.error.retry)}
          </Button>
        </>
      ) : (
        <>
          <Text variant="bodyLarge">{t(($) => $.mobile.home.signedIn)}</Text>
          <Text variant="bodyMedium">{t(($) => $.mobile.home.body)}</Text>
        </>
      )}
      <Button disabled={signingOut} loading={signingOut} mode="text" onPress={signOut}>
        {t(($) => $.app.signOut)}
      </Button>
    </Screen>
  );
}
