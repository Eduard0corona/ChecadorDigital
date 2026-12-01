// Passkeys of the identity provider (WebAuthn): asks the page for the options, runs the ceremony of the browser and posts its answer in the form.
// No inline script: the Content-Security-Policy of the pages allows scripts from this origin only.
(() => {
  'use strict';
  const form = document.querySelector('form[data-passkey]');
  if (!form) {
    return;
  }

  const creating = form.dataset.passkey === 'create';
  const button = form.querySelector('[data-passkey-start]');
  const field = form.querySelector('input[name="Credential"]');
  const status = document.getElementById('passkey-status');
  const token = form.querySelector('input[name="__RequestVerificationToken"]').value;

  if (!window.PublicKeyCredential || !navigator.credentials) {
    status.textContent = 'Este navegador no admite llaves de acceso. Usa otro método.';
    button.disabled = true;
    return;
  }

  const decode = (text) => {
    const base64 = text.replace(/-/g, '+').replace(/_/g, '/');
    const padded = base64 + '='.repeat((4 - (base64.length % 4)) % 4);
    return Uint8Array.from(atob(padded), (character) => character.charCodeAt(0)).buffer;
  };
  const encode = (buffer) => btoa(String.fromCharCode(...new Uint8Array(buffer)))
    .replace(/\+/g, '-').replace(/\//g, '_').replace(/=+$/, '');

  const serialize = (credential) => {
    if (typeof credential.toJSON === 'function') {
      return credential.toJSON();
    }

    const response = credential.response;
    const common = {
      id: credential.id,
      rawId: encode(credential.rawId),
      type: credential.type,
      authenticatorAttachment: credential.authenticatorAttachment ?? null,
      clientExtensionResults: credential.getClientExtensionResults(),
    };
    return creating
      ? {
        ...common,
        response: {
          clientDataJSON: encode(response.clientDataJSON),
          attestationObject: encode(response.attestationObject),
          transports: typeof response.getTransports === 'function' ? response.getTransports() : [],
        },
      }
      : {
        ...common,
        response: {
          clientDataJSON: encode(response.clientDataJSON),
          authenticatorData: encode(response.authenticatorData),
          signature: encode(response.signature),
          userHandle: response.userHandle ? encode(response.userHandle) : null,
        },
      };
  };

  button.addEventListener('click', async () => {
    button.disabled = true;
    status.textContent = 'Sigue las indicaciones de tu dispositivo…';
    try {
      const answer = await fetch(form.dataset.optionsUrl, {
        method: 'POST',
        headers: { RequestVerificationToken: token },
        credentials: 'same-origin',
      });
      if (!answer.ok) {
        throw new Error('options');
      }

      const options = await answer.json();
      options.challenge = decode(options.challenge);
      let credential;
      if (creating) {
        options.user.id = decode(options.user.id);
        (options.excludeCredentials ?? []).forEach((item) => { item.id = decode(item.id); });
        credential = await navigator.credentials.create({ publicKey: options });
      } else {
        (options.allowCredentials ?? []).forEach((item) => { item.id = decode(item.id); });
        credential = await navigator.credentials.get({ publicKey: options });
      }

      field.value = JSON.stringify(serialize(credential));
      form.submit();
    } catch {
      status.textContent = 'No se completó. Puedes intentarlo de nuevo o usar otro método.';
      button.disabled = false;
    }
  });
})();
