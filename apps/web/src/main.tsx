import './styles.css';
import { createI18n } from '@jornada/i18n';
import { StrictMode } from 'react';
import { createRoot } from 'react-dom/client';
import { createBrowserRouter } from 'react-router';
import { App, createQueryClient, routes } from './app/App';
import { applyTheme, readTheme } from './app/theme';

// The theme before the first paint (no inline script: the CSP has no 'unsafe-inline').
applyTheme(readTheme());

const root = document.getElementById('root');
if (root === null) {
  throw new Error('index.html has no #root.');
}

createRoot(root).render(
  <StrictMode>
    <App
      i18n={createI18n()}
      queryClient={createQueryClient()}
      router={createBrowserRouter(routes)}
    />
  </StrictMode>,
);
