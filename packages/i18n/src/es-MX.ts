/**
 * The es-MX resources (RNF-015: every visible string comes from here, never written in the code). The keys of the states
 * are those of 09 §2.5, so the same badge says the same word in the app, the web, the kiosk, the PDF and the export
 * (09 §1, principle 10). The texts of the standard states (`E-std`, 09 §2.5) live under `state`.
 *
 * i18next context: `correction.status.pendingEmployee` reads "Esperando al trabajador" for HR and, with `context: 'self'`,
 * "Esperando tu respuesta" for the worker.
 */
export const esMX = {
  punch: {
    status: {
      valid: 'Válido',
      underReview: 'En revisión',
      invalidated: 'Invalidado',
      pendingSync: 'Pendiente de envío',
    },
  },
  workday: {
    flag: {
      corrected: 'Corregido',
      disputed: 'En disputa',
      incomplete: 'Incompleta',
    },
  },
  correction: {
    status: {
      pendingEmployee: 'Esperando al trabajador',
      pendingEmployee_self: 'Esperando tu respuesta',
      pendingApproval: 'En aprobación',
      accepted: 'Aceptada',
      rejected: 'No aceptada por el trabajador',
      noResponse: 'Sin respuesta',
      employerResolved: 'Aplicada sin acuerdo (en disputa)',
      withdrawn: 'Retirada',
    },
  },
  request: {
    status: {
      pending: 'Pendiente',
      approved: 'Aprobada',
      rejected: 'Rechazada',
      cancelled: 'Cancelada',
      expired: 'Vencida',
      escalated: 'Escalada',
    },
  },
  notice: {
    status: {
      sent: 'Enviado',
      acknowledged: 'Enterado',
      linked: 'Llegada registrada',
      noArrival: 'Sin entrada',
    },
  },
  timesheet: {
    ack: {
      agreed: 'Conforme',
      objected: 'Con objeciones',
      noResponse: 'Sin respuesta',
    },
  },
  agreement: {
    status: {
      missing: 'Sin convenio aceptado',
    },
  },
  state: {
    loading: 'Actualizando…',
    error: {
      title: 'Algo salió mal',
      body: 'Intenta de nuevo.',
      retry: 'Reintentar',
      supportCode: 'Código: {{code}}',
    },
    offline: {
      cached: 'Sin conexión. Te mostramos lo guardado el {{date}} a las {{time}}.',
      draftSaved: 'Necesitas conexión para enviar esto. Guardamos tu borrador.',
    },
    forbidden: 'No tienes acceso a esta sección. Si crees que es un error, habla con RH.',
    notInPlan: 'Tu plan no incluye esta función. Habla con el administrador de tu empresa.',
    sessionExpired: 'Tu sesión terminó. Vuelve a entrar para continuar.',
  },
  form: {
    required: '(obligatorio)',
  },
} as const;

/** The shape of the resources: the reference for every other locale (en-US is Futuro, RNF-015). */
export type Resources = typeof esMX;
