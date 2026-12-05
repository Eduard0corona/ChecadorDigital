import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Button, HelperText, Text } from 'react-native-paper';
import { useActivation } from '../AppProviders';
import type { Session } from '../auth/session';
import { ActivationScreen } from './ActivationScreen';
import { Screen } from './Screen';

/**
 * The sign-in (05 §8.2): one button that opens the identity host in the browser of the system (password, second factor and tenant happen there). A
 * closed browser leaves the screen as it was; a failure says so and lets the person try again. Whoever has no account yet activates it with the code
 * of their invitation (UX-001, 9j-1).
 */
export function SignInScreen({ session }: { session: Session }) {
  const { t } = useTranslation();
  const activation = useActivation();
  const [pending, setPending] = useState(false);
  const [failed, setFailed] = useState(false);
  const [activating, setActivating] = useState(false);

  if (activating && activation !== null) {
    return (
      <ActivationScreen
        activation={activation}
        onBack={() => {
          setActivating(false);
        }}
        session={session}
      />
    );
  }

  const signIn = () => {
    setPending(true);
    setFailed(false);
    session
      .signIn()
      .catch(() => {
        setFailed(true);
      })
      .finally(() => {
        setPending(false);
      });
  };

  return (
    <Screen>
      <Text accessibilityRole="header" variant="headlineMedium">
        {t(($) => $.app.name)}
      </Text>
      <Text variant="bodyLarge">{t(($) => $.mobile.signIn.body)}</Text>
      <Button disabled={pending} loading={pending} mode="contained" onPress={signIn}>
        {t(($) => $.app.signIn)}
      </Button>
      {activation !== null && (
        <Button
          disabled={pending}
          mode="outlined"
          onPress={() => {
            setActivating(true);
          }}
        >
          {t(($) => $.mobile.signIn.activate)}
        </Button>
      )}
      {/* Only when it failed: a hidden HelperText stays in the tree with opacity 0, where a screen reader still finds it. */}
      {failed && (
        <HelperText accessibilityLiveRegion="polite" type="error" visible>
          {t(($) => $.mobile.signIn.failed)}
        </HelperText>
      )}
    </Screen>
  );
}
