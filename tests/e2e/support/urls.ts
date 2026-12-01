/** Where the hosts answer: the launch profiles `https` of Jornada.Api and Jornada.Identity, unless the environment says otherwise. */
export const apiUrl = process.env.E2E_API_URL ?? 'https://localhost:7180';
export const identityUrl = process.env.E2E_IDENTITY_URL ?? 'https://localhost:7280';
