import { Stack } from 'expo-router';
import { StatusBar } from 'expo-status-bar';
import { I18nextProvider } from 'react-i18next';
import { useColorScheme } from 'react-native';
import { PaperProvider } from 'react-native-paper';
import { SafeAreaProvider } from 'react-native-safe-area-context';
import { AppProviders } from '../src/AppProviders';
import { appConfig } from '../src/config';
import { i18n } from '../src/i18n';
import { createServices } from '../src/services';
import { themeFor } from '../src/theme';

// Once per launch: the session, the transport of @jornada/api-client and the cache.
const services = createServices(appConfig());

/**
 * The frame of every screen: the safe areas, the texts of @jornada/i18n, the theme of @jornada/tokens, which follows the system (09 §2.3), and the
 * services of the session.
 */
export default function RootLayout() {
  const scheme = useColorScheme();
  const theme = themeFor(scheme);
  return (
    <SafeAreaProvider>
      <I18nextProvider i18n={i18n}>
        <PaperProvider theme={theme}>
          <AppProviders services={services}>
            <StatusBar style={scheme === 'dark' ? 'light' : 'dark'} />
            <Stack
              screenOptions={{
                headerShown: false,
                contentStyle: { backgroundColor: theme.colors.background },
              }}
            />
          </AppProviders>
        </PaperProvider>
      </I18nextProvider>
    </SafeAreaProvider>
  );
}
