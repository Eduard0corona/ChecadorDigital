import { useTranslation } from 'react-i18next';
import { ActivityIndicator, Text } from 'react-native-paper';
import { Screen } from './Screen';

/** While the stored session is read. */
export function LoadingScreen() {
  const { t } = useTranslation();
  return (
    <Screen>
      <ActivityIndicator accessibilityLabel={t(($) => $.app.loadingSession)} />
    </Screen>
  );
}

/** RNF-028: the API no longer supports this version (426); nothing else is offered until the app is updated from its store. */
export function UpdateRequiredScreen() {
  const { t } = useTranslation();
  return (
    <Screen>
      <Text accessibilityRole="header" variant="headlineMedium">
        {t(($) => $.mobile.update.title)}
      </Text>
      <Text variant="bodyLarge">{t(($) => $.mobile.update.body)}</Text>
    </Screen>
  );
}

/** A build without its configuration (src/config.ts): it says so instead of signing in anywhere. */
export function NotConfiguredScreen() {
  const { t } = useTranslation();
  return (
    <Screen>
      <Text accessibilityRole="header" variant="headlineMedium">
        {t(($) => $.app.name)}
      </Text>
      <Text variant="bodyLarge">{t(($) => $.mobile.notConfigured)}</Text>
    </Screen>
  );
}
