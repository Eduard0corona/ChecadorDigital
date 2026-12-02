import { describe, expect, it, jest } from '@jest/globals';
import { render, screen } from '@testing-library/react-native';
import { I18nextProvider } from 'react-i18next';
import { PaperProvider } from 'react-native-paper';
import HomeScreen from '../app/index';
import { i18n } from '../src/i18n';
import { lightTheme } from '../src/theme';

// The mock that the library ships for Jest: the providers and the insets without the native side.
jest.mock(
  'react-native-safe-area-context',
  () =>
    jest.requireActual<{ default: unknown }>('react-native-safe-area-context/jest/mock').default,
);

describe('the first screen (BLK-F0-011)', () => {
  it('says the name of the app as a header and what it is for, with the texts of @jornada/i18n', async () => {
    await render(
      <I18nextProvider i18n={i18n}>
        <PaperProvider theme={lightTheme}>
          <HomeScreen />
        </PaperProvider>
      </I18nextProvider>,
    );

    expect(await screen.findByRole('header', { name: 'Jornada' })).toBeOnTheScreen();
    expect(
      screen.getByText('Aquí registrarás tu entrada, tus pausas y tu salida.'),
    ).toBeOnTheScreen();
  });
});
