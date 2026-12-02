import { useTranslation } from 'react-i18next';
import { StyleSheet, View } from 'react-native';
import { Text } from 'react-native-paper';
import { SafeAreaView } from 'react-native-safe-area-context';

/** The first screen of the app (BLK-F0-011): its name and what it is for; the sign-in with Code + PKCE arrives in the next part of the block. */
export default function HomeScreen() {
  const { t } = useTranslation();
  return (
    <SafeAreaView style={styles.screen}>
      <View style={styles.content}>
        <Text accessibilityRole="header" variant="headlineMedium">
          {t('app.name')}
        </Text>
        <Text variant="bodyLarge">{t('mobile.home.body')}</Text>
        <Text variant="bodyMedium">{t('mobile.home.signInSoon')}</Text>
      </View>
    </SafeAreaView>
  );
}

const styles = StyleSheet.create({
  screen: { flex: 1 },
  content: { flex: 1, justifyContent: 'center', gap: 16, padding: 24 },
});
