import '@fontsource/ibm-plex-mono/latin-400.css';
import '@fontsource/ibm-plex-mono/latin-600.css';
import '@fontsource/ibm-plex-sans/latin-400.css';
import '@fontsource/ibm-plex-sans/latin-600.css';
import { StrictMode } from 'react';
import { createRoot } from 'react-dom/client';
import { BrowserRouter } from 'react-router-dom';
import { App } from './App';
import { createAuthGateway } from './auth/gateway';
import { loadConfig } from './config';
import './styles.css';

const root = createRoot(document.getElementById('root')!);

try {
  const gateway = createAuthGateway((await loadConfig()).auth);
  root.render(
    <StrictMode>
      <BrowserRouter>
        <App gateway={gateway} />
      </BrowserRouter>
    </StrictMode>,
  );
} catch (error) {
  console.error(error);
  root.render(<p role="alert" className="page-message">A configuração da Admin.Web não pôde ser lida.</p>);
}
