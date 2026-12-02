import { Stack } from 'expo-router';
import { StatusBar } from 'expo-status-bar';
import { I18nextProvider } from 'react-i18next';
import { useColorScheme } from 'react-native';
import { PaperProvider } from 'react-native-paper';
import { SafeAreaProvider } from 'react-native-safe-area-context';
import { i18n } from '../src/i18n';
import { themeFor } from '../src/theme';

/** The frame of every screen: the safe areas, the texts of @jornada/i18n and the theme of @jornada/tokens, which follows the system (09 §2.3). */
export default function RootLayout() {
  const scheme = useColorScheme();
  const theme = themeFor(scheme);
  return (
    <SafeAreaProvider>
      <I18nextProvider i18n={i18n}>
        <PaperProvider theme={theme}>
          <StatusBar style={scheme === 'dark' ? 'light' : 'dark'} />
          <Stack
            screenOptions={{
              headerShown: false,
              contentStyle: { backgroundColor: theme.colors.background },
            }}
          />
        </PaperProvider>
      </I18nextProvider>
    </SafeAreaProvider>
  );
}
