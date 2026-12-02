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
    // The verbs of PunchButton (09 §2.4, UX-010 microcopy) and the names of each type of punch.
    action: {
      clockIn: 'Registrar entrada',
      clockOut: 'Registrar salida',
      breakStart: 'Iniciar comida',
      breakEnd: 'Terminar comida',
    },
    type: {
      clockIn: 'Entrada',
      clockOut: 'Salida',
      breakStart: 'Inicio de comida',
      breakEnd: 'Fin de comida',
    },
    recording: 'Registrando…',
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
  time: {
    referenceZone: '{{time}} hora base',
  },
  dialog: {
    cancel: 'Cancelar',
    reason: {
      label: 'Motivo',
      count: '{{count}} de al menos {{min}} caracteres',
    },
  },
  period: {
    previous: 'Periodo anterior',
    next: 'Periodo siguiente',
    label: 'Periodo',
  },
  filters: {
    all: 'Todos',
    label: 'Filtros',
  },
  validation: {
    summary: 'Revisa {{count}} campo:',
    summary_other: 'Revisa {{count}} campos:',
  },
  app: {
    name: 'Jornada',
    skipToContent: 'Saltar al contenido',
    mainMenu: 'Menú principal',
    userMenu: 'Tu cuenta',
    loadingSession: 'Cargando tu sesión…',
    signIn: 'Iniciar sesión',
    signOut: 'Cerrar sesión',
    theme: {
      label: 'Tema',
      light: 'Claro',
      dark: 'Oscuro',
    },
  },
  // The mobile app of the workers (BLK-F0-011).
  mobile: {
    home: {
      body: 'Aquí registrarás tu entrada, tus pausas y tu salida.',
      signedIn: 'Tu sesión está activa.',
      sessionError: 'No pudimos comprobar tu sesión. Revisa tu conexión e intenta de nuevo.',
    },
    signIn: {
      body: 'Entra con tu cuenta de la empresa para registrar tu jornada.',
      failed: 'No pudimos iniciar tu sesión. Revisa tu conexión e intenta de nuevo.',
    },
    update: {
      title: 'Actualiza la app',
      body: 'Esta versión de Jornada ya no es compatible. Actualízala desde la tienda de tu teléfono para seguir.',
    },
    notConfigured: 'Esta versión de la app no tiene configurado su servidor.',
  },
  nav: {
    home: 'Inicio',
    attendance: 'Asistencia',
    people: 'Personas',
    payPeriods: 'Periodos y nómina',
    reports: 'Reportes',
    authority: 'Autoridad',
    settings: 'Configuración',
  },
  page: {
    home: {
      title: 'Inicio',
      emptyTitle: 'Todavía no hay nada que mostrar',
      emptyBody: 'Aquí verás el resumen de tu empresa cuando empiece a registrarse la jornada.',
    },
    // UX-010 in the web of the worker, as far as the walking skeleton goes (BLK-F0-012): the state of the day, the next punch and today's punches.
    punch: {
      title: 'Registrar mi jornada',
      offShift: 'Fuera de jornada',
      workingSince: 'Trabajando desde {{time}}',
      onBreakSince: 'En comida desde {{time}}',
      methodHint: 'Desde este navegador',
      recorded: 'Listo: {{type}} a las {{time}}.',
      // RN-023: the same type again within the window, not sent (UX-010: "Ya registraste tu entrada a las 08:57").
      alreadyRecorded: {
        clockIn: 'Ya registraste tu entrada a las {{time}}.',
        clockOut: 'Ya registraste tu salida a las {{time}}.',
        breakStart: 'Ya registraste el inicio de tu comida a las {{time}}.',
        breakEnd: 'Ya registraste el fin de tu comida a las {{time}}.',
      },
      lost: 'No supimos si tu registro llegó. Vuelve a tocar el botón: si ya había llegado, no se duplicará.',
      rejected: 'No se registró. Si vuelve a pasar, habla con RH.',
      stateError: 'No pudimos cargar tu estado de hoy.',
      todayTitle: 'Tus registros de hoy',
      todayEmpty: 'Todavía no registras nada hoy.',
      todayError: 'No pudimos cargar tus registros de hoy.',
    },
    section: {
      comingTitle: 'Esta sección todavía no está lista',
      comingBody: 'Llega con los siguientes pasos del producto.',
    },
    forbidden: {
      title: 'Sin acceso',
    },
    notFound: {
      title: 'No encontramos esta página',
      body: 'Revisa la dirección o vuelve al inicio.',
      action: 'Ir al inicio',
    },
  },
  reference: {
    title: 'Página de referencia',
    intro:
      'Los patrones que copia cada pantalla: lista, detalle, formulario y estados estándar, con datos de ejemplo.',
    list: {
      title: 'Registros de la semana',
      caption: 'Registros de la semana con su hora y su estado',
      folio: 'Folio',
      worker: 'Trabajador',
      time: 'Hora',
      status: 'Estado',
    },
    filters: {
      employer: 'Razón social',
      site: 'Centro de trabajo',
    },
    state: {
      legend: 'Estado de la lista',
      data: 'Con datos',
      loading: 'Cargando',
      empty: 'Vacía',
      error: 'Con error',
    },
    empty: {
      title: 'No hay registros en este periodo',
      body: 'Cambia el periodo o los filtros para ver otros registros.',
    },
    detail: {
      title: 'Detalle del registro',
      none: 'Elige un registro de la lista para ver su detalle.',
      reject: 'Rechazar',
      rejectTitle: 'Rechazar el registro {{folio}}',
      rejectWarning: 'El trabajador verá el motivo, y el registro original se conserva.',
      rejected: 'Registro {{folio}} rechazado. Folio de la acción: {{action}}.',
    },
    form: {
      title: 'Aviso de retardo',
      minutes: 'Minutos de retardo',
      minutesHelp: 'Entre 1 y 240.',
      reason: 'Motivo',
      submit: 'Enviar aviso',
      sent: 'Aviso enviado. Folio: {{folio}}.',
      minutesError: 'Escribe un número de minutos entre 1 y 240.',
      reasonError: 'Escribe al menos 10 caracteres.',
    },
  },
} as const;

/** The shape of the resources: the reference for every other locale (en-US is Futuro, RNF-015). */
export type Resources = typeof esMX;
