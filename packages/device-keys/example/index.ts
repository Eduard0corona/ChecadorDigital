import { registerRootComponent } from 'expo';

import App from './App';

// Registers the root component for both Expo Go-style launching and a native development build.
// (`expo/AppEntry` is not used: it does not resolve inside a monorepo.)
registerRootComponent(App);
