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
  // The risk signals as whoever reviews reads them (RF-VER-012: "El motivo se muestra en lenguaje claro a RH"; 09 UX-071, `EvidencePanel`; BLK-F1-026
  // part 26a): one sentence per name of the catalogue of 06 §3.6.1 (D35), the word of each severity of RN-143 and the category of the status of a
  // punch when no signal says it (07 `StatusReasonCategory`). SUPUESTO: the words; 09 gives only the examples of the simulated location and the shared
  // phone, and the second says "en poco tiempo" because the window of `SharedDevice` has no policy yet (03 §12.3). The worker never reads these: they
  // see the category (RN-143, `page.punch.underReviewReason`).
  riskSignal: {
    code: {
      NearDuplicate: 'El mismo tipo de registro se repitió en pocos segundos',
      OffTripDestination: 'Registró fuera del destino de un viaje aprobado',
      OutsideScheduleWork: 'Registró fuera de su horario de trabajo',
      EvidenceReencoded: 'La foto traía metadatos y se limpiaron al guardarla',
      ClockSkewExceeded: 'La hora del dispositivo no coincide con la del servidor',
      PunchDuringAbsence: 'Registró durante una ausencia (vacaciones o incapacidad)',
      LowLocationAccuracy: 'La ubicación llegó con poca precisión',
      ApproximateLocationOnly: 'Solo compartió su ubicación aproximada',
      SelfieQualityLow: 'No se distingue un rostro en la foto',
      SequenceGap: 'Faltan registros intermedios del celular',
      ForeignSite: 'Registró en un centro que no es el suyo',
      KioskBurstPunches: 'Muchos registros seguidos en el mismo kiosco',
      NewDeviceLogin: 'Inició sesión en un celular nuevo',
      IpLocationMismatch: 'La red no corresponde a la ubicación reportada',
      WeakKeyStorage: 'El celular no guarda su llave en un chip seguro',
      TimeUnverifiable: 'No se pudo confirmar la hora del dispositivo',
      OfflineDelayExceeded: 'Se envió después del tiempo permitido sin conexión',
      OutOfSequence: 'No sigue el orden de su día (entrada, comida y salida)',
      ImpossibleTravel: 'Está demasiado lejos de su registro anterior para el tiempo que pasó',
      SharedDevice: 'Dos personas registraron desde el mismo celular en poco tiempo',
      DeviceMismatch: 'Registró desde un celular que no es el suyo',
      QrTokenExpired: 'El QR del kiosco ya había caducado',
      AnonymizerIp: 'Registró desde una red que oculta su ubicación (VPN o proxy)',
      DeviceIntegrityFailed: 'El celular o la app no pasaron la revisión de seguridad',
      DeviceRevokedAfterCapture: 'El celular se desvinculó después de registrar',
      KioskRevokedAfterCapture: 'El kiosco se dio de baja después de registrar',
      NewDevice: 'Registró desde un celular vinculado hace menos de 24 horas',
      EvidenceNotReceived: 'La foto que pide su regla no llegó',
      MockLocationDetected: 'Ubicación simulada detectada en el celular',
      QrTokenReplayed: 'El QR del kiosco ya se había usado',
      KioskPinMismatch: 'El PIN capturado en el kiosco no coincide',
      FaceMismatch: 'El rostro no coincide con la foto de su perfil',
      LivenessFailed: 'No se confirmó que la foto sea de una persona presente',
      KioskUnmanaged: 'El kiosco no está administrado como dispositivo de la empresa',
    },
    // A name the web does not know yet (a signal added to 06 §3.6.1 after this version of the web).
    unknown: 'Otra señal de riesgo',
    severity: {
      High: 'Alto',
      Medium: 'Medio',
      Low: 'Bajo',
      Info: 'Informativo',
      none: 'Sin señales',
    },
    category: {
      LocationNotVerified: 'No se confirmó la ubicación',
      TimeNotVerified: 'No se confirmó la hora',
      DeviceNotVerified: 'No se confirmó el dispositivo',
      IdentityNotVerified: 'No se confirmó la identidad',
      OutOfSequence: 'No sigue el orden de su día',
      ManualReview: 'Se reabrió para revisarlo de nuevo',
      none: 'Sin motivo registrado',
    },
  },
  // UX-012 in the web (`ReceiptCard`, 09 §2.4): the title by the state, the date, the place, the verification, the state, the folio and the
  // fingerprint. "Desde la web, red de la oficina" is the example of 09; the other places follow it. The methods are named with page.policies.methods.
  receipt: {
    title: {
      clockIn: 'Entrada registrada',
      clockOut: 'Salida registrada',
      breakStart: 'Inicio de comida registrado',
      breakEnd: 'Fin de comida registrado',
    },
    reviewTitle: '{{title}} — en revisión',
    date: 'Fecha',
    place: 'Lugar',
    methods: 'Verificación',
    method: '{{method}}: {{result}}',
    noMethods: 'Ninguna (tu regla de hoy no la pide)',
    result: {
      pass: 'confirmada',
      fail: 'no confirmada',
      indeterminate: 'sin dato',
    },
    status: 'Estado',
    folio: 'Folio',
    fingerprint: 'Huella',
    officeNetwork: 'Desde la web, red de la oficina',
    outsideNetwork: 'Desde la web, fuera de la red de la oficina',
    unknownNetwork: 'Desde la web, sin confirmar la red',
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
    // The catalogue of reasons of a correction (`reasonCode` of 07 POST /corrections and of POST /punches/{punchId}/request-invalidation): the one of
    // UX-022 ("Se me olvidó", "No tenía señal", "Falló la app", "Falló el kiosco", "Otro"), in the voice of the person who proposes it to the worker.
    reason: {
      ForgotToPunch: 'Se le olvidó registrar',
      NoSignal: 'No tenía señal',
      AppFailure: 'Falló la app',
      KioskFailure: 'Falló el kiosco',
      Other: 'Otro',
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
  // The states of a version of the regulatory catalogue (RF-PLT-008, UX-121): two approvals by people other than its author, then its publication.
  regulatory: {
    status: {
      draft: 'Borrador',
      awaitingSecondApproval: 'Falta la segunda aprobación',
      approved: 'Aprobada, sin publicar',
      published: 'Publicada',
      withdrawn: 'Retirada',
    },
  },
  // An asynchronous export (06 ENT-ExportJob): its status, with the words of UX-113 in the feminine of "exportación" (the confirmation of UX-075 and the
  // downloads center say the same word), and its kind (`ExportKind` of the API).
  exportJob: {
    status: {
      Queued: 'En cola',
      Running: 'Generando',
      Completed: 'Lista',
      Failed: 'Falló',
      Cancelled: 'Cancelada',
      Expired: 'Caducada',
    },
    kind: {
      Authority: 'Exportación para la autoridad',
      Payroll: 'Exportación a nómina',
      Report: 'Reporte',
      EmployeeCertificate: 'Constancia de un trabajador',
      ArcoAccess: 'Acceso a datos personales (ARCO)',
      TenantOffboarding: 'Exportación completa de la organización',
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
    // RN-007 (Presentación): every time whose state is not ServerObserved (offline, estimated) says so wherever it is shown.
    estimated: '{{time}} (estimada)',
  },
  dialog: {
    cancel: 'Cancelar',
    reason: {
      label: 'Motivo',
      count: '{{count}} de al menos {{min}} caracteres',
      countMax: '{{count}} de al menos {{min}} caracteres y hasta {{max}}',
      catalog: 'Tipo de motivo',
      choose: 'Elige uno',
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
  // KpiTile (09 §2.4, UX-070 A11y): the name of a figure for a screen reader, "Sin registrar: 3. Ver lista".
  kpi: {
    name: '{{label}}: {{value}}',
    nameWithVariation: '{{label}}: {{value}}, {{variation}}',
    link: '{{name}}. {{action}}',
    open: 'Ver detalle',
    // A tile that filters the list of its page (UX-050): the end of its name, and what it says once applied (never color alone).
    filter: 'Filtrar la lista',
    applied: 'Filtro aplicado',
    noValue: 'sin dato',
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
    // The bell of the header (09 §3.1, UX-040; BLK-F1-021 part 21d): its text, and its accessible name with the unread ones (UX-040 A11y: "3
    // notificaciones sin leer"), which a polite region also says when the number grows.
    notifications: {
      label: 'Notificaciones',
      unread: '{{count}} notificación sin leer',
      unread_other: '{{count}} notificaciones sin leer',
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
      activate: 'Activar mi cuenta',
    },
    // UX-001: the activation with the printed code or the invitation (RF-ADM-008, BLK-F1-009 part 9j-1). Step 1 of the 5 of F-01.
    activation: {
      step: 'Paso 1 de 5',
      title: 'Activa tu cuenta',
      intro: 'Escribe el código que te dio RH o que llegó en tu mensaje, y tu número de empleado.',
      code: 'Código de invitación',
      codeHelp: 'Son 8 caracteres, como aparecen en tu hoja.',
      scan: 'Escanear código impreso',
      scanHint: 'Apunta la cámara al código QR de tu hoja de activación.',
      camera: 'Cámara para leer el código QR',
      cameraWhy:
        'Para leer el código QR de tu hoja, Jornada necesita la cámara. Solo la usa en esta pantalla y no guarda fotos.',
      allowCamera: 'Permitir la cámara',
      cameraDenied:
        'La cámara está desactivada para Jornada. Actívala en Ajustes o escribe el código de tu hoja.',
      openSettings: 'Abrir Ajustes',
      notInvitationQr: 'Ese código QR no es de una hoja de activación de Jornada.',
      typeCode: 'Escribir el código',
      employeeNumber: 'Número de empleado',
      continue: 'Continuar',
      invalid:
        'Revisa el código y tu número de empleado. Si venció o ya lo usaste, pide otro a RH.',
      rateLimited: 'Hiciste demasiados intentos. Espera unos minutos y vuelve a intentarlo.',
      offline: 'Necesitas conexión para activar tu cuenta.',
      otpSentSms: 'Te enviamos un código al celular terminado en {{destination}}.',
      otpSentEmail: 'Te enviamos un código a {{destination}}.',
      otp: 'Código de 6 dígitos',
      verify: 'Verificar',
      otpInvalid: 'El código no es correcto o ya venció. Revisa el último que te enviamos.',
      resend: 'Reenviar código',
      resendIn: 'Reenviar código en {{seconds}} s',
      notYours: '¿No es tu correo o tu celular? Habla con RH.',
      password: 'Ahora crea tu contraseña en la página segura de Jornada.',
      passwordHelp: 'Tienes 15 minutos. Si pasan, vuelve a escribir el código.',
      createPassword: 'Crear mi contraseña',
      passwordFailed:
        'No pudimos abrir la página para crear tu contraseña. Revisa tu conexión e intenta de nuevo.',
      back: 'Ya tengo cuenta',
      restart: 'Volver a escribir el código',
    },
    update: {
      title: 'Actualiza la app',
      body: 'Esta versión de Jornada ya no es compatible. Actualízala desde la tienda de tu teléfono para seguir.',
    },
    notConfigured: 'Esta versión de la app no tiene configurado su servidor.',
  },
  nav: {
    home: 'Inicio',
    // The portal of the worker in the web (`/mi`, 09 §3.4 `[WT]`, UX-010): its entry of the menu and its title.
    myDay: 'Mi jornada',
    // UX-020/021 in the portal of the worker (`/mi/historial`, 09 §3.2; BLK-F1-022 part 22b): its entry of the menu and its title.
    myHistory: 'Mi historial',
    // UX-024 in the portal of the worker (`/mi/semana`, 09 §3.2; BLK-F1-028 part 28g-1): its entry of the menu and the title of the list.
    myTimesheets: 'Mi resumen semanal',
    // UX-042 in the portal of the worker (`/mi/documentos`, 09 §3.2): its entry of the menu and its title.
    myDocuments: 'Mis documentos',
    // UX-050 (09 §3.4: the start page of the manager; BLK-F1-032 part 32g-2): the people of the team today, for whoever holds Team.View over others.
    teamToday: 'Mi equipo hoy',
    // UX-051 (09 §3.4: "Aprobaciones", after "Mi equipo hoy"; BLK-F2-004 part 4f-1): the inbox, for whoever decides approvals (Approval.Decide).
    approvals: 'Aprobaciones',
    attendance: 'Asistencia',
    // UX-072 (09 §3.5: "Asistencia — … Correcciones y disputas (UX-072)"; BLK-F1-022 part 22c), for whoever reads the corrections of others.
    corrections: 'Correcciones y disputas',
    // The conformity view for HR and managers (no UX id yet, PA-028-60) (BLK-F1-028 part 28g-2a): the conformity of the weekly summaries of a week, for whoever reads them over others.
    timesheetProgress: 'Resúmenes semanales',
    objectionCases: 'Casos de objeción',
    people: 'Personas',
    payPeriods: 'Periodos y nómina',
    reports: 'Reportes',
    // UX-113 (09 §3.5, "Reportes — … Descargas"): the downloads center, for every person of the web.
    downloads: 'Descargas',
    authority: 'Autoridad',
    // UX-076 (09 §3.5, "Autoridad — … Bitácora de auditoría y de exportaciones"): the audit log, for whoever reads it (Audit.View).
    auditLog: 'Bitácora',
    settings: 'Configuración',
    regulatoryCatalog: 'Catálogo normativo',
    schedules: 'Horarios',
    policies: 'Políticas',
    officeNetwork: 'Red de la oficina',
    employers: 'Razones sociales',
    sites: 'Centros de trabajo',
    structure: 'Estructura',
    roles: 'Roles y usuarios',
    assistant: 'Asistente',
    agreements: 'Convenio y aviso de privacidad',
    // UX-099 (09 §3.5: "Privacidad: ARCO y retención"; BLK-F1-033 part 33j-3): today its tab "Retención por litigio".
    privacy: 'Privacidad',
  },
  // The states of Mexico by their INEGI code ("01" to "32"), as the SAT and the IMSS write an address (BLK-F1-008 part 8c-1).
  geo: {
    states: {
      '01': 'Aguascalientes',
      '02': 'Baja California',
      '03': 'Baja California Sur',
      '04': 'Campeche',
      '05': 'Coahuila de Zaragoza',
      '06': 'Colima',
      '07': 'Chiapas',
      '08': 'Chihuahua',
      '09': 'Ciudad de México',
      '10': 'Durango',
      '11': 'Guanajuato',
      '12': 'Guerrero',
      '13': 'Hidalgo',
      '14': 'Jalisco',
      '15': 'Estado de México',
      '16': 'Michoacán de Ocampo',
      '17': 'Morelos',
      '18': 'Nayarit',
      '19': 'Nuevo León',
      '20': 'Oaxaca',
      '21': 'Puebla',
      '22': 'Querétaro',
      '23': 'Quintana Roo',
      '24': 'San Luis Potosí',
      '25': 'Sinaloa',
      '26': 'Sonora',
      '27': 'Tabasco',
      '28': 'Tamaulipas',
      '29': 'Tlaxcala',
      '30': 'Veracruz de Ignacio de la Llave',
      '31': 'Yucatán',
      '32': 'Zacatecas',
    },
    // The IANA zones of Mexico (zone1970.tab), by the region its comment names: the choices of the zone of a work site (RF-ADM-003).
    zones: {
      'America/Mexico_City': 'Centro de México',
      'America/Cancun': 'Quintana Roo',
      'America/Merida': 'Campeche y Yucatán',
      'America/Monterrey': 'Durango; Coahuila, Nuevo León y Tamaulipas (casi todo)',
      'America/Matamoros': 'Coahuila, Nuevo León y Tamaulipas (frontera con EE. UU.)',
      'America/Chihuahua': 'Chihuahua (casi todo)',
      'America/Ciudad_Juarez': 'Chihuahua (frontera con EE. UU., oeste)',
      'America/Ojinaga': 'Chihuahua (frontera con EE. UU., este)',
      'America/Mazatlan': 'Baja California Sur, Nayarit (casi todo) y Sinaloa',
      'America/Bahia_Banderas': 'Bahía de Banderas',
      'America/Hermosillo': 'Sonora',
      'America/Tijuana': 'Baja California',
    },
  },
  // The map of the web (ADR-022, BLK-F1-010 part 10f-2): its region, the tools of the editor of zones and the words of the controls of MapLibre.
  map: {
    label: 'Mapa',
    editor: {
      label: 'Mapa para dibujar la zona',
      tools: 'Herramientas de la zona',
      circle: 'Dibujar un círculo',
      polygon: 'Dibujar un polígono',
      edit: 'Mover o ajustar la zona',
      clear: 'Borrar la zona',
      hint: {
        circle: 'Haz clic en el centro y otra vez donde termina el radio.',
        polygon: 'Haz clic en cada vértice y en el primero para cerrar el polígono.',
        edit: 'Arrastra la zona o sus vértices.',
      },
    },
    // The keys of MapLibre (its `locale` option).
    controls: {
      title: 'Mapa',
      zoomIn: 'Acercar',
      zoomOut: 'Alejar',
      resetBearing: 'Orientar al norte',
      attribution: 'Mostrar u ocultar la atribución',
      close: 'Cerrar',
      marker: 'Marcador',
    },
  },
  // The fields of a postal address of a company (an employer's fiscal address, a work site's address; 06 PostalAddress), shared by their forms.
  address: {
    street: 'Calle',
    streetError: 'Escribe la calle, hasta 150 caracteres.',
    exteriorNumber: 'Número exterior',
    exteriorNumberError: 'Escribe el número exterior, hasta 30 caracteres; por ejemplo, 120 o S/N.',
    interiorNumber: 'Número interior (opcional)',
    interiorNumberError: 'El número interior lleva hasta 30 caracteres.',
    neighborhood: 'Colonia',
    neighborhoodError: 'Escribe la colonia, hasta 120 caracteres.',
    postalCode: 'Código postal',
    postalCodeError: 'El código postal lleva cinco dígitos.',
    municipality: 'Municipio o alcaldía',
    municipalityError: 'Escribe el municipio o la alcaldía, hasta 120 caracteres.',
    locality: 'Localidad (opcional)',
    localityError: 'La localidad lleva hasta 120 caracteres.',
    state: 'Entidad federativa',
    statePlaceholder: 'Elige la entidad',
    stateError: 'Elige la entidad federativa.',
  },
  page: {
    home: {
      title: 'Inicio',
      emptyTitle: 'Todavía no hay nada que mostrar',
      emptyBody: 'Aquí verás el resumen de tu empresa cuando empiece a registrarse la jornada.',
      // UX-070, the board of HR, basic (BLK-F1-032 part 32g-1): the row of today and the row of the defensibility of the register.
      today: {
        title: 'Hoy',
        present: 'Presentes / Programados',
        presentValue: '{{present}} de {{scheduled}}',
        notRegistered: 'Sin registrar',
        late: 'Retardos',
        underReview: 'En revisión',
        kiosksOffline: 'Kioscos sin conexión',
        updatedMoment: 'Actualizado hace un momento',
        updatedSeconds: 'Actualizado hace {{seconds}} s',
        updatedMinutes: 'Actualizado hace {{minutes}} min',
        updatedAt: 'Actualizado a las {{time}}',
        stale: 'No pudimos actualizar estas cifras. Lo intentaremos de nuevo en 30 segundos.',
      },
      quality: {
        title: 'Defendibilidad del registro',
        period: 'Del {{from}} al {{to}} · calculado {{time}}',
        agreementRate: 'Convenio aceptado',
        disputedWorkdays: 'Jornadas en disputa',
        incompleteWorkdays: 'Jornadas incompletas',
      },
      zone: 'Las horas son de la Ciudad de México.',
      empty: {
        title: 'Aún no hay registros',
        body: 'Completa el asistente para empezar.',
        action: 'Ir al asistente',
      },
    },
    // UX-050 "Mi equipo hoy" in the web (09 §5.2, §6.5, §6.6; BLK-F1-032 part 32g-2): the shift and the scope, the counters that filter the list, the
    // people by urgency with the words of UX-050 ("Sin registrar", never "Falta"), and the CSV of the list (07 GET /team/today/export).
    teamToday: {
      title: 'Mi equipo hoy',
      intro:
        'Quién está, quién no ha registrado su entrada y quién tiene algo en revisión, de lo más urgente a lo menos urgente. Se actualiza cada 30 segundos.',
      // The way to the conformity of the weekly summaries of the team (BLK-F1-028 part 28g-2a), with the permission of that page.
      summaries: 'Ver los resúmenes semanales del equipo',
      filters: {
        legend: 'Qué personas ver',
        shift: 'Turno',
        allDay: 'Todo el día',
        shiftOption: 'Turno {{start}} · {{value}} persona',
        shiftOption_other: 'Turno {{start}} · {{value}} personas',
        shiftOnly: 'Turno {{start}}',
        scope: 'Alcance',
        scopeAll: 'Todas las personas que alcanzas',
        scopeDirect: 'Solo tu equipo directo',
        scopeChain: 'Toda tu cadena de mando',
      },
      counters: {
        title: 'Contadores',
        help: 'Toca Presentes, Sin registrar o En revisión para ver solo a esas personas en la lista; tócalo otra vez para ver a todas.',
        people: '{{value}} persona',
        people_other: '{{value}} personas',
        scheduled: 'Programados',
        present: 'Presentes',
        presentDetail: '{{working}} trabajando · {{onBreak}} en pausa',
        late: 'Con retardo',
        lateNotified: 'Avisaron que llegan tarde',
        notRegistered: 'Sin registrar',
        absentJustified: 'Ausentes justificados',
        traveling: 'De viaje',
        remote: 'Remotos',
        underReview: 'En revisión',
        alerts: 'Alertas',
      },
      // The only live region of the page while it updates (UX-050 A11y: "anuncia solo cambios de Sin registrar").
      live: 'Sin registrar: ahora {{value}} persona',
      live_other: 'Sin registrar: ahora {{value}} personas',
      stale: 'No pudimos actualizar la lista. Lo intentaremos de nuevo en 30 segundos.',
      list: {
        title: 'Personas',
        caption: 'Personas de tu equipo hoy, de la más urgente a la menos urgente',
        person: 'Persona',
        state: 'Estado',
        time: 'Hora',
        workMode: 'Modalidad',
        flags: 'Observaciones',
        noName: 'Nombre no disponible',
        clockIn: 'Entrada',
        expectedStart: 'Entrada programada',
        noTime: 'Sin hora',
        noFlags: 'Ninguna',
        filtered: 'Solo «{{label}}»: {{shown}} de {{loaded}} persona cargada.',
        filtered_other: 'Solo «{{label}}»: {{shown}} de {{loaded}} personas cargadas.',
        filteredNone: 'Nadie de la lista cargada está en «{{label}}».',
        clearFilter: 'Quitar el filtro',
        moreNote:
          'Hay más personas en tu equipo: el filtro solo revisa a las que ya cargaste. Usa «Cargar más personas» al final de la lista.',
        more: 'Cargar más personas',
        moreFailed: 'No pudimos cargar más personas. Intenta de nuevo.',
      },
      // The states of 07 GET /team/today with the words of UX-050 and of the CSV of part 32e-2.
      states: {
        NotRegistered: 'Sin registrar',
        Pending: 'Por llegar',
        Working: 'Trabajando',
        OnBreak: 'En pausa',
        Finished: 'Salió',
        NotScheduled: 'No programado hoy',
        unknown: 'Sin dato',
      },
      workModes: {
        OnSite: 'Presencial',
        Remote: 'Remoto',
        Field: 'Campo',
        unknown: 'Sin dato',
      },
      flags: {
        missingPunch: 'Marcaje faltante',
      },
      zone: 'Las horas son las de la zona del centro de trabajo de cada persona.',
      empty: {
        title: 'Hoy no hay nadie programado en tu equipo.',
        body: 'Cuando alguien de tu equipo tenga horario hoy, aparecerá aquí.',
      },
      export: {
        button: 'Exportar lista (CSV)',
        busy: 'Exportando…',
        help: 'Incluye a todas las personas del turno y el alcance elegidos, aunque filtres la lista con un contador, en un archivo CSV que abre una hoja de cálculo.',
        done: 'Descargamos {{name}}.',
        // 05 §8.3, 07 §2.2 (x-reauth): the CSV of the list needs a recent authentication; the sign-in comes back here.
        reauth: {
          title: 'Confirma tu identidad para exportar',
          body: 'Exportar la lista pide que hayas iniciado sesión hace poco. Confirma tu identidad y vuelve a esta página.',
          expired:
            'Exportar la lista pide que hayas iniciado sesión hace poco, así que no se descargó nada. Confirma tu identidad y vuelve a esta página para exportarla.',
        },
        tooLarge: {
          title: 'La lista es demasiado grande',
          body: 'Tiene más de 10,000 personas y no cabe en un solo archivo. Elige un turno o tu equipo directo y vuelve a exportar.',
        },
        rateLimited: {
          title: 'Espera un momento',
          body: 'Se pidieron muchas exportaciones seguidas. Vuelve a intentarlo en {{seconds}} segundos.',
          bodyNoTime:
            'Se pidieron muchas exportaciones seguidas. Vuelve a intentarlo en un momento.',
        },
        offline: {
          title: 'Sin conexión',
          body: 'No pudimos exportar la lista. Revisa tu conexión e intenta de nuevo.',
        },
        forbidden: {
          title: 'Sin permiso para exportar',
          body: 'No tienes permiso para exportar esta lista. Si crees que es un error, habla con RH.',
        },
        failed: {
          title: 'No pudimos exportar la lista',
          body: 'Intenta de nuevo.',
        },
      },
    },
    // UX-051 "Bandeja de aprobaciones" in the web (09 UX-051; BLK-F2-004 part 4f-1): the steps that wait for the decision of the person (07 GET
    // /approvals/inbox), with "Aprobar", "Rechazar" and "Ver más" on each card; the page of a step (UX-052) is `detail`. The batch mode comes later.
    approvals: {
      title: 'Aprobaciones',
      intro:
        'Las solicitudes que esperan tu decisión, primero las que vencen antes. Cada una se aprueba o se rechaza por separado.',
      listTitle: 'Solicitudes por decidir',
      filters: {
        types: 'Filtrar por tipo',
        all: 'Todas',
        PunchCorrection: 'Correcciones',
        other: 'Otras',
        dueSoon: 'Vencen hoy',
        dueSoonHelp:
          '«Vencen hoy»: las que escalan en las próximas 24 horas y las que ya vencieron.',
        // The filter of scope of HR (part 4f-3b-2, PA-F2-004-61): by the work site the worker is assigned to today, never widened by itself.
        site: 'Centro actual del trabajador',
        allSites: 'Todo mi alcance',
        siteHelp:
          'Por el centro al que está adscrita hoy cada persona, no el del día de la solicitud. No cambia quién decide.',
        sitesFailed: 'No pudimos cargar los centros. Puedes ver todo tu alcance.',
        siteReading: 'Leyendo las personas del centro…',
        siteFailed:
          'No pudimos leer las personas de ese centro, así que no mostramos solicitudes con este filtro.',
        siteRetry: 'Leer otra vez',
        siteWhole: 'Ver todo mi alcance',
        partial: 'Todavía leemos más solicitudes; los números pueden cambiar.',
        counting: 'contando',
      },
      types: {
        PunchCorrection: 'Corrección de registro',
        other: 'Otra solicitud',
      },
      empty: {
        title: 'Todo al día',
        body: 'No tienes solicitudes pendientes.',
      },
      filtered: {
        title: 'No hay solicitudes con estos filtros',
        body: 'Quita un filtro para ver las demás.',
      },
      card: {
        heading: '{{name}} · {{type}}',
        unnamed: 'Sin nombre',
        someone: 'una persona sin nombre',
        day: '{{weekday}} {{date}}',
        reason: 'Motivo: {{reason}}',
        unknown:
          'Esta web aún no muestra los datos de esta solicitud, así que no se puede decidir desde aquí.',
        escalated: 'Escalada a ti',
        due: {
          in: 'Vence en {{duration}}',
          at: 'Vence el {{date}} a las {{time}}',
          ago: 'Venció hace {{duration}}',
          passed: 'Venció el {{date}} a las {{time}}',
          none: 'Sin vencimiento',
        },
        context: {
          label: 'Contexto',
          LateArrivals90Days: '{{count}} retardo en 90 días',
          LateArrivals90Days_other: '{{count}} retardos en 90 días',
        },
        approve: 'Aprobar',
        reject: 'Rechazar',
        approveLabel: 'Aprobar la corrección de {{name}} del {{day}}',
        rejectLabel: 'Rechazar la corrección de {{name}} del {{day}}',
        more: 'Ver más',
        moreLabel: 'Ver más de la corrección de {{name}} del {{day}}',
        moreOther: 'Ver más de la solicitud de {{name}}',
      },
      // UX-052, the page of one step (BLK-F2-004 parts 4f-3a-1, 4f-3a-2, 4f-3b-1 and 4f-3b-2; 07 GET /approvals/{stepId}): its person, type and
      // status, its data, the panel of context by type, the timeline and, while it waits, "Aprobar", "Aprobar con otro valor" (a correction),
      // "Rechazar" and, for HR, "Reasignar".
      detail: {
        back: 'Volver a la bandeja',
        dataTitle: 'Datos de la solicitud',
        opened: 'Empezó a esperar una decisión{{when}}.',
        status: {
          Superseded: 'Reasignada',
          Skipped: 'Omitida',
          other: 'Ya no está pendiente',
        },
        resolution: {
          at: ' el {{date}} a las {{time}}',
          decided: {
            someone: 'Esta solicitud ya la resolvió {{name}}{{when}}.',
            you: 'Ya la resolviste tú{{when}}.',
            nobody: 'Esta solicitud ya se resolvió{{when}}.',
          },
          withChanges: 'Se aprobó con cambios.',
          superseded: {
            someone:
              '{{name}} pasó esta solicitud a otra persona{{when}}. Solo puedes consultarla.',
            you: 'Pasaste tú esta solicitud a otra persona{{when}}. Solo puedes consultarla.',
            nobody: 'Esta solicitud pasó a otra persona{{when}}. Solo puedes consultarla.',
          },
          cancelled:
            'Esta solicitud se canceló{{when}} y ya no espera una decisión. Solo puedes consultarla.',
          skipped: 'Este paso de la solicitud se omitió{{when}}. Solo puedes consultarla.',
          other: 'Esta solicitud ya no espera una decisión{{when}}. Solo puedes consultarla.',
        },
        sending: 'Registrando tu decisión…',
        applied: 'Tu decisión ya se había registrado. La solicitud está actualizada.',
        refused: {
          resolved: 'No se registró tu decisión: esta solicitud ya se resolvió o se canceló.',
          resolvedBy: 'No se registró tu decisión. {{resolution}}',
          changed:
            'La solicitud cambió mientras la veías. Ya está actualizada: revísala y vuelve a decidir.',
          gone: 'No se registró tu decisión: esta solicitud ya no está a tu alcance o se canceló.',
        },
        notFound: {
          title: 'No encontramos esta solicitud o ya no está a tu alcance',
          body: 'En la bandeja están las que esperan tu decisión.',
        },
        zone: 'Las horas del registro y de lo propuesto están en la zona horaria de la jornada; las demás, en la de la Ciudad de México.',
        // "Aprobar con otro valor" of a correction (RN-187, part 4f-3b-1): the request is not applied and the person gets the value as a proposal.
        counter: {
          action: 'Aprobar con otro valor',
          actionLabel: 'Aprobar con otro valor la corrección de {{name}} del {{day}}',
          title: 'Aprobar con otro valor',
          intro:
            'Lo que pidió la persona no se aplica. Le llega tu valor como un cambio propuesto y decide si lo acepta. Su registro no cambia hasta que lo acepte.',
          legend: 'El valor que propones',
          help: 'Empieza con lo que pidió la persona. Cambia lo que no sea correcto.',
          same: 'Es lo mismo que pidió la persona. Cambia el valor o, si estás de acuerdo, usa «Aprobar».',
          zoneLoading: 'Leyendo la zona horaria de la jornada…',
          zoneFailed:
            'No pudimos leer la jornada de la persona para saber su zona horaria, así que desde aquí no puedes proponer otra hora. Puedes aprobarla como está o rechazarla.',
          zoneRetry: 'Leer otra vez',
          zoneUnknown:
            'La jornada de la persona no tiene registros ni horario de ese día, así que no sabemos su zona horaria y desde aquí no puedes proponer otra hora. Puedes aprobarla como está o rechazarla.',
          submit: 'Aprobar con este valor',
          cancel: 'Cancelar',
        },
        // The panel of context by type of UX-052 (part 4f-3b-2).
        context: {
          title: 'Contexto',
          otherType: 'Esta web aún no muestra el contexto de este tipo de solicitud.',
          noAccess:
            'No tienes acceso a las correcciones de otras personas, así que aquí solo ves los datos de la solicitud.',
          loading: 'Leyendo la corrección…',
          notFound: 'La corrección de esta solicitud no está a tu alcance.',
          failed: 'No pudimos leer la corrección de esta solicitud.',
          retry: 'Leer otra vez',
          reason: 'Motivo: {{reason}}. {{text}}',
          whole: 'Ver la corrección completa',
        },
        timeline: {
          title: 'Línea de tiempo',
          opened: 'Empezó a esperar una decisión (nivel {{level}})',
          escalated: 'Se escaló',
          noTime: 'La hora del escalamiento todavía no se muestra.',
          you: 'Tú',
          resolved: {
            Approved: 'Se aprobó',
            Rejected: 'Se rechazó',
            Superseded: 'Pasó a otra persona',
            Cancelled: 'Se canceló',
            Skipped: 'Se omitió',
            other: 'Dejó de esperar una decisión',
          },
          loading: 'Leyendo los pasos de la corrección…',
        },
        // "Reasignar" (A-4, RN-205; part 4f-3b-2): the step goes to HR of the scope of the person, with a reason of the catalog.
        reassign: {
          action: 'Reasignar',
          actionLabel: 'Reasignar la solicitud de {{name}}',
          title: 'Reasignar',
          target: 'La solicitud de {{name}} pasará a RH del alcance de la persona.',
          intro:
            'Reasignar no decide la solicitud: la decide quien la reciba. Quien la esperaba ya no podrá decidirla.',
          reason: 'Motivo',
          reasons: {
            ApproverUnavailable: 'Quien la decide no está disponible',
            WrongApprover: 'No le corresponde decidirla',
            ApproverConflict: 'Quien la decide tiene un conflicto',
            Other: 'Otro motivo',
          },
          reasonMissing: 'Elige un motivo.',
          submit: 'Pasar a RH',
          cancel: 'Cancelar',
          resultLabel: 'Resultado de la reasignación',
          sending: 'Registrando la reasignación…',
          done: 'Reasignada: la solicitud de {{name}} ahora espera a RH del alcance de la persona.',
          applied: 'La reasignación ya se había registrado. La solicitud está actualizada.',
          newStep: 'Ver la solicitud reasignada',
          refused: {
            ownRecord:
              'No se reasignó: no puedes reasignar una solicitud tuya ni pasarla a la persona de la que trata.',
            forbidden: 'No tienes permiso para reasignar esta solicitud.',
            gone: 'No se reasignó: esta solicitud ya no está a tu alcance o se canceló. Ya está actualizada.',
            notAllowed:
              'No se reasignó: la solicitud ya no espera una decisión o ya espera a RH del alcance. Ya está actualizada.',
            changed:
              'La solicitud cambió mientras la veías. Ya está actualizada: revísala y vuelve a reasignarla.',
            running: 'La reasignación se sigue registrando. Intenta de nuevo en unos segundos.',
            unknown:
              'No sabemos si se registró la reasignación porque se perdió la respuesta. Intenta de nuevo: no se registrará dos veces.',
            invalid: 'No se pudo registrar la reasignación.',
            other: 'No se pudo registrar la reasignación.',
          },
        },
      },
      reject: {
        title: 'Rechazar la corrección de {{name}} del {{day}}',
        warning: 'La corrección no se aplica y el registro queda como está.',
        comment: 'Comentario',
        confirm: 'Rechazar',
      },
      // 09 §2 "Sesión vencida": the comment of a rejection refused by a 401 is kept for the way to the sign-in and back (app/drafts.ts).
      draft: {
        kept: 'Guardamos tu comentario solo en esta pestaña del navegador, por {{minutes}} minutos: al volver lo verás para rechazar la solicitud.',
        notKept:
          'Este navegador no nos dejó guardar tu comentario: cópialo antes de volver a entrar.',
        restored:
          'Recuperamos el comentario que escribiste antes de volver a entrar. Todavía no se envía.',
      },
      result: {
        label: 'Resultado de tu decisión',
        approved: 'Aprobada: la corrección de {{name}} del {{day}}.',
        approvedWithChanges:
          'Aprobada con otro valor: la corrección de {{name}} del {{day}}. Ahora la persona decide si acepta tu valor.',
        rejected: 'Rechazada: la corrección de {{name}} del {{day}}.',
        applied: 'Tu decisión ya se había registrado. La bandeja está actualizada.',
      },
      refused: {
        resolved: 'Esta solicitud ya se resolvió o se canceló. La bandeja está actualizada.',
        changed:
          'La solicitud cambió mientras la veías. La bandeja está actualizada: revísala y vuelve a decidir.',
        gone: 'Esta solicitud ya no está en tu bandeja: se canceló o quedó fuera de tu alcance. La bandeja está actualizada.',
        ownRecord: 'No puedes decidir una solicitud sobre tu propio registro.',
        forbidden: 'No tienes permiso para decidir esta solicitud.',
        running: 'Tu decisión se sigue registrando. Intenta de nuevo en unos segundos.',
        unknown:
          'No sabemos si se registró tu decisión porque se perdió la respuesta. Intenta de nuevo: no se registrará dos veces.',
        invalid: 'No se pudo registrar la decisión.',
        sequence:
          'No se registró tu decisión: con ese valor, un registro de la jornada queda fuera de orden. Revisa el valor que propones.',
        other: 'No se pudo registrar la decisión.',
      },
      retry: 'Intentar de nuevo',
      session: {
        title: 'Tu sesión terminó',
        body: 'Vuelve a entrar para continuar.',
        action: 'Volver a entrar',
      },
      notes: {
        zone: 'Las horas del registro y de lo propuesto están en la zona horaria de la jornada; los vencimientos, en la de la Ciudad de México.',
        estimated:
          'Una hora propuesta siempre dice «(estimada)»: la declaró quien la propuso y el servidor no la observó. La hora vigente se muestra como quedó; esta bandeja no sabe si fue estimada.',
      },
    },
    // UX-071 "Revisión de marcajes", its list (09 UX-071; RF-VER-014; BLK-F1-026 part 26a): the punches under review the person reaches, by risk and
    // then by age (07 GET /punch-reviews), with the filters of RF-VER-014 (work site, reason, dates and risk). The empty state is the one of UX-071.
    punchReviews: {
      title: 'Revisión de marcajes',
      intro:
        'Los marcajes en revisión de las personas a tu alcance: primero los de riesgo más alto y, en cada nivel, los más antiguos. Mientras se revisan cuentan para la jornada, y ninguna señal descuenta ni sanciona por sí sola.',
      filters: {
        legend: 'Filtros de la revisión',
        severity: 'Riesgo',
        allSeverities: 'Todos los riesgos',
        signal: 'Motivo',
        allSignals: 'Todos los motivos',
        workSite: 'Centro',
        allWorkSites: 'Todos los centros',
        loadingWorkSites: 'Cargando los centros…',
        workSitesFailed: 'No pudimos cargar los centros. Puedes filtrar por lo demás.',
        from: 'Desde',
        to: 'Hasta',
        datesHelp: 'Por el día del marcaje en la zona horaria de referencia de cada trabajador.',
        dateOutOfRange: 'Escribe una fecha entre 1970 y 9999.',
        toBeforeFrom: '«Hasta» no puede ser antes de «Desde».',
        apply: 'Aplicar filtros',
        clear: 'Limpiar filtros',
      },
      list: {
        heading: 'Marcajes en revisión',
        caption:
          'Marcajes en revisión, del riesgo más alto al más bajo y, en cada nivel, del más antiguo al más reciente',
        worker: 'Trabajador',
        when: 'Fecha y hora',
        type: 'Tipo',
        method: 'Método',
        reason: 'Motivo',
        risk: 'Riesgo',
        age: 'Antigüedad',
        folio: 'Folio {{folio}}',
        dateTime: '{{date}}, {{time}}',
        noMethod: 'Ninguno',
        otherMethod: 'Otro método',
        loaded: 'Se muestra {{count}} marcaje en revisión.',
        loaded_other: 'Se muestran {{count}} marcajes en revisión.',
        moreAvailable: 'Hay más: usa «Cargar más» al final de la lista.',
        more: 'Cargar más',
        zone: 'Fecha y hora en la zona horaria de referencia de cada trabajador. Una hora «(estimada)» se registró sin conexión y el servidor no la observó.',
      },
      // The age of a punch (antigüedad, 09 UX-071): from its official time to now by the clock of the server.
      age: {
        now: 'hace un momento',
        minutes: 'hace {{count}} min',
        hours: 'hace {{count}} h',
        days: 'hace {{count}} día',
        days_other: 'hace {{count}} días',
      },
      empty: {
        title: 'No hay marcajes en revisión. ¡Todo al día!',
        body: 'Cuando un marcaje de las personas a tu alcance quede en revisión, aparecerá aquí.',
        filteredTitle: 'Ningún marcaje en revisión con estos filtros',
        filteredBody: 'Prueba con otros filtros o límpialos.',
      },
      failure: {
        workSiteGoneTitle: 'El centro elegido ya no existe',
        workSiteGoneBody: 'Elige otro centro o limpia los filtros.',
        invalidTitle: 'No pudimos aplicar estos filtros',
        invalidBody: 'Revisa las fechas e intenta de nuevo.',
        offlineTitle: 'Sin conexión',
        offlineBody: 'Revisa tu conexión e intenta de nuevo.',
      },
      // The search by folio of UX-071 (RF-MAR-012 CA1: "RH puede buscar el marcaje por ese folio"; BLK-F1-026 part 26b) over 07 GET /punches?folio=,
      // for whoever reads the punches of others (Punch.View). The API answers the punch without its worker, so it opens in the panel only when it is
      // one of the punches of the inbox loaded.
      folio: {
        heading: 'Buscar por folio',
        label: 'Folio',
        help: 'Como aparece en el comprobante, por ejemplo J-7K3P9-Q2D4X. Puedes escribirlo sin guiones.',
        invalid: 'Escribe un folio como J-7K3P9-Q2D4X.',
        search: 'Buscar',
        notFound: 'Ningún marcaje a tu alcance tiene ese folio.',
        found: 'Folio {{folio}}: {{type}} del {{when}}',
        workSite: 'Centro: {{name}}',
        open: 'Ver el detalle',
        openContext: 'del marcaje {{folio}}',
        notLoaded:
          'Está en revisión, pero no entre los marcajes cargados. Limpia los filtros o usa «Cargar más» para verlo en la lista.',
        forbidden: 'No tienes acceso a la búsqueda de marcajes.',
        rejected: 'La búsqueda no aceptó ese folio. Revísalo e intenta de nuevo.',
        offline: 'Sin conexión. Revisa tu conexión e intenta de nuevo.',
        failed: 'No pudimos buscar el folio. Intenta de nuevo.',
      },
      // UX-071, its right side: the `EvidencePanel` of 09 §2.4 of the punch open, without its exact location and without its photo (BLK-F1-026 part
      // 26b; D31): why it is under review, the result of each method, how it arrived, the note of the worker (D30) and their last 14 days, with
      // "Validar" (V) and "Siguiente"/"Anterior" (J/K), shortcuts that are announced and can be turned off (WCAG 2.1.4).
      evidence: {
        heading: 'Detalle del marcaje',
        pick: 'Elige un marcaje de la lista para ver por qué está en revisión, cómo llegó, la nota del trabajador y sus últimos 14 días.',
        open: '{{name}}: ver el detalle de su marcaje del {{when}}',
        subtitle: '{{type}} del {{when}}',
        position: 'Marcaje {{position}} de {{count}} cargados.',
        moved: 'Marcaje {{position}} de {{count}}: {{name}}, {{type}} del {{when}}.',
        movedLabel: 'Marcaje abierto',
        loading: 'Cargando el detalle…',
        facts: {
          folio: 'Folio',
          status: 'Estado',
          workSite: 'Centro',
          municipality: 'Municipio del registro',
          risk: 'Riesgo',
          openCorrection: 'Tiene una corrección abierta.',
        },
        reasons: {
          heading: 'Motivo y señales',
          severity: 'riesgo {{severity}}',
        },
        methods: {
          heading: 'Verificación',
          none: 'Su regla no pidió ningún método.',
          item: '{{method}}: {{result}}',
          result: {
            Pass: 'se confirmó',
            Fail: 'no se confirmó',
            Inside: 'dentro de la zona',
            Outside: 'fuera de la zona',
            Indeterminate: 'no se pudo saber',
            Pending: 'pendiente',
            unknown: 'resultado desconocido',
          },
        },
        arrival: {
          heading: 'Cómo llegó',
          channel: 'Canal',
          channels: {
            App: 'App del celular',
            Kiosk: 'Kiosco',
            Web: 'Web',
            Correction: 'Corrección aceptada',
            SupervisorAssisted: 'Con un supervisor',
            unknown: 'Otro canal',
          },
          connection: 'Conexión',
          offline: 'Se registró sin conexión y se envió después',
          online: 'En línea',
          received: 'Recibido por el servidor',
        },
        note: {
          heading: 'Nota del trabajador',
          none: 'No dejó nota sobre este marcaje.',
          written: 'Escrita el {{date}} a las {{time}}.',
          removed: 'El texto de esta nota ya se borró al vencer su plazo de conservación.',
          failed: 'No pudimos cargar la nota.',
        },
        history: {
          heading: 'Últimos 14 días',
          range: 'Del {{from}} al {{to}}:',
          none: 'sin registros.',
          valid: '{{count}} válido',
          valid_other: '{{count}} válidos',
          underReview: '{{count}} en revisión',
          underReview_other: '{{count}} en revisión',
          invalidated: '{{count}} invalidado',
          invalidated_other: '{{count}} invalidados',
          show: 'Ver día por día',
          caption:
            'Registros de {{name}} del {{from}} al {{to}}, del día más reciente al más antiguo',
          day: 'Día',
          punches: 'Registros',
          dayName: '{{weekday}} {{date}}',
          punch: '{{type}} {{time}}',
          current: 'este marcaje',
          empty: 'Sin registros',
          loading: 'Cargando sus últimos 14 días…',
          failed: 'No pudimos cargar sus últimos 14 días.',
        },
        unavailable: {
          noAccess:
            'Tu rol no permite ver el detalle de los marcajes. La lista muestra su motivo y su riesgo.',
          forbidden: 'No tienes acceso al detalle de este marcaje.',
          goneTitle: 'Este marcaje ya no está en tu bandeja',
          goneBody:
            'Ya no existe o ya no está a tu alcance. Aplica los filtros de nuevo para ver la bandeja al día.',
          offline: 'Sin conexión. Revisa tu conexión e intenta de nuevo.',
        },
        actions: {
          comment: 'Comentario de la validación',
          commentHelp: 'Opcional. Hasta 1,000 caracteres.',
          validate: 'Validar',
          validateContext: 'el marcaje de {{name}}',
          validating: 'Validando…',
          previous: 'Anterior',
          next: 'Siguiente',
          settled: 'Ya no está en revisión: no hay nada que validar.',
          readOnly: 'Solo lectura: tu rol no valida marcajes.',
        },
        result: {
          label: 'Resultado de la revisión',
          validated: 'Validaste el marcaje {{folio}} de {{name}}. Ahora está «Válido».',
          notUnderReview:
            'El marcaje {{folio}} ya no estaba en revisión. Te mostramos su estado actual.',
          running:
            'La validación del marcaje {{folio}} sigue en proceso. Intenta de nuevo en unos segundos.',
          ownPunch:
            'No puedes validar el marcaje {{folio}}: nadie valida sus propios marcajes. Pide a otra persona que lo revise.',
          forbidden: 'No tienes permiso para validar el marcaje {{folio}}.',
          gone: 'El marcaje {{folio}} ya no está en tu bandeja: ya no existe o ya no está a tu alcance.',
          // The answer was lost (no connection, or a 5xx): the API may have validated it (07 §1.4). The same key goes again, and the punch is read again
          // meanwhile.
          offline:
            'Sin conexión: no sabemos si el marcaje {{folio}} se validó. Intenta de nuevo; no se validará dos veces.',
          serverError:
            'No sabemos si el marcaje {{folio}} se validó: el servidor no respondió. Intenta de nuevo; no se validará dos veces.',
          failed: 'No pudimos validar el marcaje {{folio}}. Intenta de nuevo.',
        },
        shortcuts: {
          toggle: 'Usar atajos de teclado',
          on: 'V valida el marcaje abierto, J abre el siguiente y K el anterior. No funcionan mientras escribes en un campo.',
          off: 'Los atajos están desactivados. Usa los botones «Validar», «Siguiente» y «Anterior».',
          // For whoever proposes corrections (Correction.Propose): I opens "Proponer invalidación" (UX-071).
          onWithInvalidation:
            'V valida el marcaje abierto, I propone invalidarlo, J abre el siguiente y K el anterior. No funcionan mientras escribes en un campo.',
          offWithInvalidation:
            'Los atajos están desactivados. Usa los botones «Validar», «Proponer invalidación», «Siguiente» y «Anterior».',
        },
      },
      // UX-071 "Proponer invalidación" (atajo I; RN-170; BLK-F1-026 part 26g) over 07 POST /punches/{punchId}/request-invalidation: a proposal of the
      // correction InvalidatePunch to the worker, with a reason of the catalogue and its text. The punch stays under review and in the computation until
      // the worker accepts it, and nothing changes if they do not (D14): no text ever says the punch was invalidated or removed.
      invalidation: {
        propose: 'Proponer invalidación',
        proposeContext: 'del marcaje de {{name}}',
        dialog: {
          title: 'Proponer la invalidación del marcaje {{folio}}',
          warning:
            'Es una propuesta a {{name}}, no una invalidación: el marcaje sigue en revisión y cuenta en su jornada hasta que acepte. Si no acepta o no responde, no cambia nada. Verá el motivo que escribas.',
          confirm: 'Proponer invalidación',
          // The punch already has a correction without resolving (07 PunchDetail.openCorrectionId): RN-160 and RN-187 let only its proposer or HR replace it.
          replaces:
            'Ya tiene una corrección sin resolver: si la propusiste tú o eres de RH, esta propuesta la retira y toma su lugar; si no, no se propondrá nada.',
        },
        result: {
          label: 'Resultado de la propuesta de invalidación',
          proposed:
            'Propusiste a {{name}} invalidar el marcaje {{folio}}. Sigue en revisión y cuenta en su jornada hasta que acepte la propuesta; si no la acepta, no cambia nada.',
          due: 'Tiene hasta el {{date}} para responder.',
          // 409 without Retry-After: the proposal of that key was already made and its answer lost (07 §1.4).
          applied:
            'La propuesta de invalidar el marcaje {{folio}} ya se había enviado, pero su respuesta se perdió. Sigue en revisión y cuenta en su jornada hasta que {{name}} acepte.',
          notUnderReview: 'No se propuso nada: el marcaje {{folio}} ya no estaba en revisión.',
          alreadyOpen:
            'No se propuso la invalidación del marcaje {{folio}}: ya tiene una corrección sin resolver que no puedes reemplazar. Solo quien la propuso o RH pueden hacerlo.',
          busy: 'No se propuso la invalidación del marcaje {{folio}}: se estaba registrando otro cambio de su trabajador. Intenta de nuevo; conservamos tu motivo.',
          running:
            'La propuesta de invalidar el marcaje {{folio}} sigue en proceso. Intenta de nuevo en unos segundos.',
          ownPunch:
            'No puedes proponer la invalidación del marcaje {{folio}}: nadie propone correcciones a su propio registro. Pide a otra persona que lo revise.',
          forbidden: 'No tienes permiso para proponer la invalidación del marcaje {{folio}}.',
          gone: 'No se propuso la invalidación del marcaje {{folio}}: ya no existe o no puedes proponer correcciones a su trabajador. Un jefe las propone solo si la política de su empresa lo permite.',
          sequence:
            'No se propuso la invalidación del marcaje {{folio}}: sin él, otro marcaje de la jornada quedaría fuera de orden (por ejemplo, una salida sin su entrada).',
          // The answer was lost (no connection, or a 5xx): the API may have made the proposal (07 §1.4). The same reason goes again with the same key.
          offline:
            'Sin conexión: no sabemos si se propuso la invalidación del marcaje {{folio}}. Vuelve a enviarla: conservamos tu motivo y no se propondrá dos veces.',
          serverError:
            'No sabemos si se propuso la invalidación del marcaje {{folio}}: el servidor no respondió. Vuelve a enviarla: conservamos tu motivo y no se propondrá dos veces.',
          failed: 'No pudimos proponer la invalidación del marcaje {{folio}}. Intenta de nuevo.',
        },
      },
      // UX-071, the validation in batch (RN-206; BLK-F1-026 part 26f) over 07 POST /punch-reviews/validate-batch: a box per row, "Validar
      // seleccionados (N)" and a confirmation with the count and the reasons included. "Seleccionar todos" leaves out the punches of risk Alto, which
      // are marked one by one (UX-071, Validaciones), and a batch holds at most 50 punches.
      batch: {
        column: 'Lote',
        help: 'Marca los marcajes que ya revisaste para validarlos juntos, hasta 50 por lote. «Seleccionar todos» deja fuera los de riesgo Alto: márcalos uno por uno.',
        selectAll: 'Seleccionar todos menos los de riesgo Alto, hasta 50',
        select: 'Incluir en el lote el marcaje de {{name}} del {{when}}',
        highRisk:
          'Riesgo Alto: «Seleccionar todos» no lo incluye. Márcalo solo si ya revisaste su evidencia.',
        limit:
          'Llegaste al máximo de 50 marcajes por lote. Valida estos y después elige los demás.',
        validate: 'Validar seleccionados ({{count}})',
        dialog: {
          title: '¿Validar {{count}} marcaje en revisión?',
          title_other: '¿Validar {{count}} marcajes en revisión?',
          body: 'Cada uno pasará a «Válido» y quedará registrado que tú lo validaste. El marcaje no cambia: ni su hora ni sus datos.',
          reasons: 'Motivos incluidos',
          reason: '{{reason}}: {{count}} marcaje',
          reason_other: '{{reason}}: {{count}} marcajes',
          highRisk: 'Incluye {{count}} marcaje de riesgo Alto que marcaste tú.',
          highRisk_other: 'Incluye {{count}} marcajes de riesgo Alto que marcaste uno por uno.',
          comment: 'Comentario para todos',
          commentHelp: 'Opcional. Cada marcaje lo guarda en su historial. Hasta 1,000 caracteres.',
          confirm: 'Validar {{count}} marcaje',
          confirm_other: 'Validar {{count}} marcajes',
        },
        result: {
          label: 'Resultado de la validación en lote',
          validated: 'Se validó el marcaje del lote.',
          validated_other: 'Se validaron los {{count}} marcajes del lote.',
          partial: 'Se validó {{count}} de {{total}} marcajes.',
          partial_other: 'Se validaron {{count}} de {{total}} marcajes.',
          none: 'No se validó el marcaje del lote.',
          none_other: 'No se validó ninguno de los {{count}} marcajes del lote.',
          failures: 'No se validó {{count}} marcaje:',
          failures_other: 'No se validaron {{count}} marcajes:',
          // One punch of the batch that the API did not validate (07 PunchValidationOutcome.outcome), by its folio (09 §2.5).
          item: {
            ownPunch: 'Marcaje {{folio}} de {{name}}: nadie valida sus propios marcajes.',
            notUnderReview:
              'Marcaje {{folio}} de {{name}}: ya no estaba en revisión. Te mostramos su estado actual.',
            // For a role that does not read the punches (no Punch.View): its state is not read again.
            notUnderReviewUnread:
              'Marcaje {{folio}} de {{name}}: ya no estaba en revisión. Aplica los filtros de nuevo para ver la bandeja al día.',
            busy: 'Marcaje {{folio}} de {{name}}: se estaba registrando otro cambio de su trabajador. Sigue seleccionado para que lo intentes de nuevo.',
            failed: 'Marcaje {{folio}} de {{name}}: no se validó.',
          },
          // The answer of the batch was lost: the API may have validated it (07 §1.4). The same key goes again, and the punches are read again.
          offline:
            'Sin conexión: no sabemos si se validó el marcaje del lote. Revisa la lista e intenta de nuevo; no se validará dos veces.',
          offline_other:
            'Sin conexión: no sabemos si se validaron los {{count}} marcajes del lote. Revisa la lista e intenta de nuevo con los que sigan seleccionados; ninguno se validará dos veces.',
          serverError:
            'No sabemos si se validó el marcaje del lote: el servidor no respondió. Revisa la lista e intenta de nuevo; no se validará dos veces.',
          serverError_other:
            'No sabemos si se validaron los {{count}} marcajes del lote: el servidor no respondió. Revisa la lista e intenta de nuevo con los que sigan seleccionados; ninguno se validará dos veces.',
          running: 'La validación del lote sigue en proceso. Intenta de nuevo en unos segundos.',
          applied:
            'El lote ya se había aplicado, pero su respuesta se perdió. Te mostramos el estado de cada marcaje en la lista.',
          // The same, for a role that does not read the punches (no Punch.View): nothing is read again, so the marks go and the inbox is applied again.
          appliedUnread:
            'El lote ya se había aplicado, pero su respuesta se perdió. Quitamos sus marcas: aplica los filtros de nuevo para ver la bandeja al día.',
          gone: 'No se validó ninguno: uno o más marcajes ya no están en tu bandeja (ya no existen o ya no están a tu alcance). Aplica los filtros de nuevo para ver la bandeja al día.',
          forbidden: 'No se validó ninguno: no tienes permiso para validar estos marcajes.',
          invalid:
            'No se validó ninguno: un lote lleva de 1 a 50 marcajes distintos y un comentario de hasta 1,000 caracteres.',
          failed: 'No pudimos validar el lote. Intenta de nuevo.',
        },
      },
    },
    // UX-072 "Correcciones y disputas" (09 UX-072; BLK-F1-022 part 22c): the corrections of the workers in scope by tab (07 GET /corrections), each with
    // its detail (GET /corrections/{correctionId}), and the actions of HR on a proposal the worker rejected or did not answer, one at a time (RN-164).
    corrections: {
      title: 'Correcciones y disputas',
      intro:
        'Da seguimiento a las correcciones de las personas a tu alcance y resuelve las que el trabajador no aceptó. Cada corrección se resuelve por separado: no hay acciones en lote.',
      unknownStatus: 'Otro estado',
      dateTime: '{{date}} {{time}}',
      requestedHelp:
        'Cambios que pidieron los trabajadores y esperan la decisión de su aprobador. Se aprueban o rechazan en la bandeja de aprobaciones.',
      tabs: {
        label: 'Pestañas de correcciones',
        waiting: 'Esperando al trabajador',
        rejected: 'No aceptadas',
        noResponse: 'Sin respuesta',
        disputed: 'En disputa',
        requested: 'Solicitadas por trabajadores',
        // The counter: what the first page brought (07 gives no totals), and its unit for a screen reader.
        more: '{{count}} o más',
        unit: 'corrección',
        unit_other: 'correcciones',
        unitMore: 'correcciones',
        unknown: 'sin conteo todavía',
      },
      kind: {
        AddPunch: 'Agregar un registro',
        ChangeTime: 'Cambiar la hora',
        ChangeType: 'Cambiar el tipo',
        InvalidatePunch: 'Invalidar el registro',
        ReassignWorkdayDate: 'Cambiar de jornada',
        other: 'Otro cambio',
      },
      origin: {
        Employee: 'Solicitada por el trabajador',
        Manager: 'Propuesta por el jefe',
        Hr: 'Propuesta por RH',
        Objection: 'Por una objeción al resumen semanal',
        other: 'Otro origen',
      },
      empty: {
        waiting: 'No hay correcciones esperando al trabajador.',
        rejected: 'No hay correcciones no aceptadas.',
        noResponse: 'No hay correcciones sin respuesta.',
        disputed: 'No hay disputas.',
        requested: 'No hay solicitudes de trabajadores pendientes.',
        body: 'Cuando haya una, aparecerá aquí.',
      },
      failure: {
        offlineTitle: 'Sin conexión',
        offlineBody: 'Revisa tu conexión e intenta de nuevo.',
      },
      list: {
        caption: 'Correcciones: {{tab}}, de la propuesta más reciente a la más antigua',
        worker: 'Trabajador',
        workday: 'Jornada',
        change: 'Registrado → propuesto',
        author: 'Autor',
        status: 'Estado',
        dates: 'Fechas',
        open: 'Ver la corrección de {{name}} de la jornada del {{date}}',
        unknownAuthor: 'Sin dato del autor',
        loaded: 'Se muestra {{count}} corrección.',
        loaded_other: 'Se muestran {{count}} correcciones.',
        moreAvailable: 'Hay más: usa «Cargar más» al final de la lista.',
        more: 'Cargar {{count}} más',
        zone: 'Las horas del registro y de lo propuesto están en la zona horaria de la jornada; las fechas de propuesta, plazo y cambios, en la de la Ciudad de México.',
        estimated:
          'Una hora propuesta siempre dice «(estimada)»: la declaró quien la propuso y el servidor no la observó. La hora registrada se muestra como quedó; esta lista no sabe si fue estimada: lo dice el detalle de cada corrección.',
      },
      dates: {
        proposed: 'Propuesta: {{when}}',
        due: 'Vence: {{when}}',
        applied: 'Aplicada: {{when}}',
        changed: 'Último cambio: {{when}}',
      },
      values: {
        heading: 'Valores',
        recordedLabel: 'Registrado:',
        inForceLabel: 'Vigente:',
        proposedLabel: 'Propuesto:',
        punch: '{{type}} {{time}}',
        timeOnDate: '{{time}} del {{date}}',
        type: 'Tipo: {{type}}',
        invalidate: 'Invalidar el registro',
        reassign: 'Pasar a la jornada del {{date}}',
        unknown: 'Sin dato',
        none: 'Sin registro (se agrega uno)',
        folio: 'folio {{folio}}',
        sameAsRecorded: 'Igual al registrado',
        evidenceUnknown: 'sin dato de si su hora es estimada',
        evidenceChecking: 'verificando si su hora es estimada…',
        estimatedNote:
          'Una hora «(estimada)» no la observó el servidor: la declaró quien la propuso o se registró sin conexión. Nunca es una hora certificada.',
      },
      actor: {
        system: 'El sistema',
        unknown: 'Una persona sin nombre a la vista',
      },
      detail: {
        back: 'Volver a Correcciones y disputas',
        title: 'Corrección de {{name}}, jornada del {{date}}',
        titleNoName: 'Corrección de la jornada del {{date}}',
        workday: 'Ver la jornada del {{date}}',
        extemporaneous: 'Corrige un periodo cerrado: se registra como ajuste extemporáneo.',
        kind: 'Qué cambia',
        origin: 'Origen',
        proposedBy: 'Propuesta por',
        byAt: '{{who}}, {{when}}',
        reason: 'Motivo',
        textErased: 'el texto ya no se conserva',
        due: 'Plazo de respuesta',
        applied: 'Aplicada',
        notFound: {
          title: 'No encontrada o fuera de tu alcance',
          body: 'Revisa el enlace o vuelve a la lista de correcciones.',
        },
      },
      counter: {
        heading: 'Contrapropuesta del trabajador',
        body: 'Propone: {{value}}.',
        reason: 'Su motivo: {{text}}',
      },
      timeline: {
        heading: 'Pasos',
        event: {
          Proposed: 'Propuesta al trabajador',
          Requested: 'Solicitada por el trabajador',
          ApprovedAsIs: 'Aprobada',
          ApprovedWithChanges: 'Aprobada con cambios',
          Accepted: 'Aceptada por el trabajador',
          Rejected: 'No aceptada',
          CounterProposed: 'Contrapropuesta',
          NoResponse: 'Sin respuesta en el plazo',
          Withdrawn: 'Retirada',
          EmployerResolved: 'Aplicada sin acuerdo del trabajador (en disputa)',
          other: 'Otro paso',
        },
        reauthenticated: 'confirmó su identidad',
        note: 'Comentario: {{text}}',
        justification: 'Justificación: {{text}}',
        evidence: 'Evidencia: {{text}}',
      },
      actions: {
        heading: 'Acciones',
        help: 'El trabajador no aceptó esta propuesta o no respondió a tiempo. Puedes retirarla o aplicarla sin su acuerdo, una por una.',
        withdraw: 'Retirar',
        resolve: 'Aplicar sin acuerdo',
        subject: 'Corrección de {{name}}: {{value}}.',
        subjectNoName: 'Corrección: {{value}}.',
        withdrawDialog: {
          title: '¿Retirar la corrección?',
          body: 'El registro y su valor vigente no cambian, y el registro queda libre para otra corrección.',
        },
        dialog: {
          title: 'Aplicar sin acuerdo',
          warning:
            'Quedará marcada como en disputa / no aceptada por el trabajador en reportes, exportación a nómina y exportación para la autoridad. El trabajador recibirá tu justificación.',
          justification: 'Justificación',
          evidence: 'Evidencia',
          evidenceHelp:
            'Describe el documento o el hecho que respalda la corrección (por ejemplo, la bitácora de la caseta). Los adjuntos llegarán después.',
          acknowledge: 'Entiendo las consecuencias',
        },
        reauth: {
          title: 'Confirma tu identidad',
          body: 'Aplicar sin acuerdo pide haber confirmado tu identidad en los últimos 10 minutos. Vuelve a entrar y regresarás a esta corrección.',
          expired:
            'No se aplicó: tu confirmación de identidad venció. Vuelve a entrar y aplícala de nuevo.',
        },
        // 09 §2.5 "Sesión vencida": any 401 that is not ReauthenticationRequired (the session of the browser ended).
        session: {
          title: 'Tu sesión terminó',
          expired: 'No se hizo: tu sesión terminó. Vuelve a entrar para continuar.',
          action: 'Volver a entrar',
        },
        draft: {
          kept: 'Guardamos la justificación y la evidencia solo en esta pestaña del navegador, por {{minutes}} minutos: al volver las verás en «Aplicar sin acuerdo», con la casilla sin marcar.',
          notKept:
            'Este navegador no nos dejó guardar la justificación ni la evidencia: cópialas antes de volver a entrar.',
          restored:
            'Recuperamos la justificación y la evidencia que escribiste antes de volver a entrar: las verás al abrir «Aplicar sin acuerdo», con la casilla sin marcar. Todavía no se aplica.',
        },
        resultLabel: 'Resultado de la acción',
        resolved:
          'Aplicada sin acuerdo: la corrección queda en disputa. El trabajador recibirá tu justificación.',
        resolvedFolio:
          'Aplicada sin acuerdo: el registro con folio {{folio}} queda en disputa. El trabajador recibirá tu justificación.',
        withdrawn: 'Retirada: el registro y su valor vigente no cambiaron.',
        failure: {
          offline:
            'No sabemos si se hizo: no hubo conexión. Intenta de nuevo; se enviará lo mismo y no se hará dos veces.',
          serverError:
            'No sabemos si se hizo: el servidor no respondió bien. Intenta de nuevo; se enviará lo mismo y no se hará dos veces.',
          reauth: 'Tu confirmación de identidad venció.',
          ownRecord: 'No se hizo: nadie resuelve una corrección de su propio registro.',
          forbidden: 'No se hizo: no tienes permiso para esta acción sobre esta corrección.',
          gone: 'No se hizo: la corrección ya no existe o ya no está a tu alcance.',
          running: 'Todavía se está procesando. Intenta de nuevo en unos segundos.',
          applied:
            'Ya se había hecho, pero su respuesta se perdió. Mostramos la corrección al día.',
          state:
            'No se hizo: la corrección ya no espera una resolución (cambió de estado, o el trabajador contrapropuso y su solicitud espera aprobación). Mostramos la corrección al día.',
          notApplicable:
            'No se hizo: el registro agregado cae en una hora en que el trabajador no tenía relación laboral con este empleador.',
          busy: 'No se hizo: otro cambio del trabajador se estaba registrando. Intenta de nuevo.',
          invalid:
            'No se hizo: escribe la justificación y la evidencia, cada una de hasta 1,000 caracteres.',
          failed: 'No pudimos hacerlo. Intenta de nuevo.',
        },
      },
      // "Nueva corrección" of UX-072 (BLK-F1-022 part 22d): the worker and the workday, then the sheet of UX-055.
      newCorrection: {
        action: 'Nueva corrección',
        title: 'Nueva corrección',
        intro:
          'Elige a la persona y la jornada; después propones el cambio en la hoja de esa jornada. Cada corrección es para una sola persona.',
        workerError: 'Elige a una persona.',
        date: 'Jornada',
        dateHelp: 'El día de la jornada que quieres corregir; no puede ser un día futuro.',
        dateError: 'Escribe la fecha de una jornada que no sea futura.',
        submit: 'Continuar',
        cancel: 'Cancelar',
      },
      // "Proponer corrección" of UX-055 and "Nueva propuesta" of UX-072 (09 F-10; BLK-F1-022 part 22d): one sheet for both.
      propose: {
        action: 'Proponer corrección',
        again: 'Nueva propuesta',
        title: 'Proponer corrección',
        titleDay: 'Proponer corrección · {{day}}',
        back: 'Volver a la jornada',
        intro:
          'El registro original nunca cambia. La persona verá tu propuesta y decide si la acepta; mientras no la acepte, su registro se queda como está.',
        replacing:
          'Nueva propuesta en lugar de la anterior: la hoja trae lo que se había propuesto. Escribe el motivo de esta.',
        replacingWorker:
          'Nueva propuesta en lugar de la anterior: la hoja trae la hora que dio la persona al no aceptarla. Escribe el motivo de esta.',
        replacingMissing:
          'No encontramos la propuesta anterior en esta jornada: llena la hoja desde el principio.',
        replacingAdd:
          'Una propuesta que agrega un registro no reemplaza a la anterior: si ya no aplica, retírala en su página.',
        kind: 'Qué cambia',
        kindError: 'Elige qué cambia.',
        kindHelp: {
          AddPunch: 'Falta un registro, por ejemplo la salida.',
          ChangeTime: 'La hora de un registro no es la correcta.',
          ChangeType: 'El registro es de otro tipo, por ejemplo una salida y no una entrada.',
          InvalidatePunch:
            'El registro no debió contar. No se borra: queda invalidado si la persona acepta.',
          ReassignWorkdayDate:
            'El registro pertenece a la jornada del día anterior o del siguiente.',
        },
        punch: 'Registro',
        punchPlaceholder: 'Elige un registro',
        punchOption: '{{value}} · folio {{folio}}',
        punchOpen: '{{value}} · folio {{folio}} · con una corrección pendiente',
        punchHelp:
          'Si el registro ya tiene una corrección pendiente o no aceptada, la nueva toma su lugar solo si tú puedes retirarla.',
        punchError: 'Elige el registro que cambia.',
        noPunches:
          'Esta jornada no tiene registros que se puedan corregir: solo puedes proponer agregar uno.',
        type: 'Tipo de registro',
        typePlaceholder: 'Elige un tipo',
        typeError: 'Elige el tipo de registro.',
        sameType: 'Es el mismo tipo que ya tiene el registro.',
        date: 'Día de la hora',
        dateHelp: 'Una salida después de medianoche cae en el día siguiente.',
        time: 'Hora (24 h, zona {{zone}})',
        timeHelp:
          'La hora del reloj de la jornada, por ejemplo 18:05. Siempre se mostrará como estimada.',
        timeError: 'Escribe una hora válida, de 00:00 a 23:59.',
        timeSkipped:
          'Esa hora no existe en la zona de la jornada por el cambio de horario. Escribe otra.',
        timeFuture: 'La hora no puede ser posterior a la actual.',
        sameTime: 'Es la misma hora que ya tiene el registro.',
        workdayDate: 'Pasar a la jornada del',
        workdayDatePlaceholder: 'Elige el día',
        workdayDateError: 'Elige el día anterior o el siguiente.',
        reasonCode: 'Motivo',
        reasonPlaceholder: 'Elige un motivo',
        reasonCodeError: 'Elige un motivo.',
        reasonText: 'Explica el motivo',
        reasonTextHelp: 'Lo leerá la persona. De 10 a 1,000 caracteres.',
        reasonTextError: 'Escribe el motivo, de 10 a 1,000 caracteres.',
        evidence:
          'Los adjuntos de evidencia llegarán después: describe en el motivo el documento o el hecho que respalda el cambio.',
        preview: {
          heading: 'Así lo verá la persona',
          titleHr: 'RH propone un cambio en tu registro',
          titleManager: 'Tu jefe o jefa propone un cambio en tu registro',
          day: 'Jornada del {{day}}',
          none: 'Sin registro',
          reason: 'Motivo: {{reason}}: {{text}}',
          due: 'Tendrá un plazo para responder que fija la política de la empresa (5 días naturales si no dice otro). Si no responde, el cambio no se aplica solo.',
          explanation:
            'Si aceptas, este será tu registro oficial. Si no aceptas, se queda como estaba y RH verá tu respuesta. El registro original nunca se borra.',
        },
        simulate: 'Revisar la secuencia',
        simulation: {
          heading: 'La jornada con tu propuesta',
          valid: 'La secuencia de la jornada queda en orden.',
          invalid:
            'La secuencia queda fuera de orden: el sistema no aceptará esta propuesta. Revisa los registros marcados.',
          item: '{{type}} {{time}}',
          proposed: 'lo que propones',
          offending: 'fuera de secuencia',
          verdict: {
            InSequence: 'en orden',
            MissingClockIn: 'sin entrada antes',
            OutOfSequence: 'fuera de orden',
            other: 'otro resultado',
          },
          unknownEvidence: 'sin dato de si su hora es estimada',
          failed: 'No pudimos revisar la secuencia. Revisa los campos e intenta de nuevo.',
        },
        submit: 'Enviar propuesta',
        cancel: 'Cancelar',
        resultLabel: 'Resultado de la propuesta',
        sent: 'Propuesta enviada: espera la respuesta de la persona.',
        sentDue:
          'Propuesta enviada: espera la respuesta de la persona hasta el {{date}} a las {{time}} (zona {{zone}}). Si no responde, el cambio no se aplica solo: queda sin respuesta y RH decide.',
        open: 'Ver la corrección',
        failure: {
          offline:
            'No sabemos si se envió: no hubo conexión. Intenta de nuevo; se enviará lo mismo y no se hará dos veces.',
          serverError:
            'No sabemos si se envió: el servidor no respondió bien. Intenta de nuevo; se enviará lo mismo y no se hará dos veces.',
          reauth: 'No se envió: confirma tu identidad y vuelve a intentarlo.',
          ownRecord: 'No se envió: nadie propone cambios a su propio registro.',
          forbidden: 'No se envió: no tienes permiso para proponer cambios en este registro.',
          gone: 'No se envió: la persona o el registro no existen, no están a tu alcance o su política no permite que su jefe proponga cambios.',
          running: 'Todavía se está procesando. Intenta de nuevo en unos segundos.',
          applied:
            'Ya se había enviado, pero su respuesta se perdió. Revisa la jornada: la propuesta está ahí.',
          state:
            'No se envió: el registro ya está invalidado. Propón agregar uno nuevo en su lugar.',
          notApplicable: 'No se envió: el cambio no se puede aplicar a este registro.',
          busy: 'No se envió: otro cambio de la persona se estaba registrando. Intenta de nuevo.',
          invalid: 'No se envió: revisa los campos marcados.',
          failed: 'No pudimos enviarla. Intenta de nuevo.',
          alreadyOpen:
            'No se envió: el registro ya tiene una corrección que tú no puedes retirar. Espera a que se resuelva.',
          sequence:
            'No se envió: la propuesta deja fuera de secuencia la jornada. Usa «Revisar la secuencia» para ver qué registro.',
          changed: 'No se envió: la jornada cambió. Revísala y vuelve a intentarlo.',
          window: 'No se envió: la jornada ya está fuera del plazo para cambios.',
        },
      },
    },
    // UX-023 in the web of the worker (09 §3.2 `/mi/correcciones/{id}`, F-10; BLK-F1-022 part 22d): one change at a time, never "aceptar todas" (D14).
    myCorrection: {
      back: 'Volver a mi historial',
      title: {
        Hr: 'RH propone un cambio en tu registro',
        Manager: 'Tu jefe o jefa propone un cambio en tu registro',
        Objection: 'RH propone un cambio en tu registro por tu objeción',
        Employee: 'Tu solicitud de cambio',
        other: 'Un cambio a tu registro',
      },
      position: 'Cambio {{index}} de {{count}} por revisar',
      next: 'Revisar el siguiente cambio',
      remaining: 'Te queda {{count}} cambio por revisar.',
      remaining_other: 'Te quedan {{count}} cambios por revisar.',
      day: 'Jornada del {{day}}',
      reason: 'Motivo',
      proposedBy: 'Propuso',
      byAt: '{{who}}, el {{date}} a las {{time}}',
      textErased: 'el texto ya no se conserva',
      zone: 'Fechas y horas en la zona {{zone}}.',
      zoneFallback: 'Fechas en la zona {{zone}}: no pudimos leer la zona de tu jornada.',
      due: 'Responde a más tardar el {{day}} a las {{time}} ({{left}}).',
      left: 'queda {{count}} día',
      left_other: 'quedan {{count}} días',
      leftToday: 'vence hoy',
      explanation:
        'Si aceptas, este será tu registro oficial. Si no aceptas, se queda como estaba y RH verá tu respuesta. El registro original nunca se borra.',
      noTacit:
        'Si no respondes, el cambio no se aplica solo: RH decide y, si lo aplica, queda marcado como no aceptado por ti.',
      actions: 'Tu respuesta',
      accept: 'Acepto el cambio',
      reject: 'No acepto',
      rejectForm: {
        heading: 'No acepto el cambio',
        comment: 'Por qué no lo aceptas',
        commentHelp: 'Lo leerá RH. De 10 a 1,000 caracteres.',
        commentError: 'Escribe por qué no lo aceptas, de 10 a 1,000 caracteres.',
        counter: '¿Cuál es la hora correcta?',
        counterHelp:
          'Opcional. Si la escribes, tu hora queda como solicitud y la revisa quien aprueba tus cambios. Se mostrará como estimada.',
        counterDate: 'Día de la hora correcta',
        counterTime: 'Hora correcta (24 h, zona {{zone}})',
        counterError: 'Escribe una hora válida, de 00:00 a 23:59, o déjala vacía.',
        counterSkipped: 'Esa hora no existe en la zona de tu jornada por el cambio de horario.',
        counterFuture: 'La hora no puede ser posterior a la actual.',
        counterSame: 'Es la misma hora que te proponen: si estás de acuerdo, acepta el cambio.',
        submit: 'Enviar mi respuesta',
        cancel: 'Cancelar',
      },
      reauth: {
        title: 'Confirma tu identidad',
        body: 'Tu empresa pide confirmar tu identidad para aceptar un cambio. Vuelve a entrar; regresarás a este cambio para aceptarlo.',
        expired:
          'No se aceptó: tu empresa pide confirmar tu identidad. Vuelve a entrar; regresarás a este cambio para aceptarlo.',
      },
      // 07 §2.2 asks for it only to accept; if the API ever asks for it to reject, the answer is said the same way.
      reauthReject: {
        title: 'Confirma tu identidad',
        body: 'Tu empresa pide confirmar tu identidad para responder un cambio. Vuelve a entrar; regresarás a este cambio.',
        expired:
          'No se envió tu respuesta: tu empresa pide confirmar tu identidad. Vuelve a entrar; regresarás a este cambio.',
      },
      // 09 §2.5 "Sesión vencida": any other 401 (the session of the browser ended).
      session: {
        title: 'Tu sesión terminó',
        accept: 'No se aceptó: tu sesión terminó. Vuelve a entrar para continuar.',
        reject: 'No se envió tu respuesta: tu sesión terminó. Vuelve a entrar para continuar.',
        action: 'Volver a entrar',
      },
      draft: {
        kept: 'Guardamos lo que escribiste solo en esta pestaña del navegador, por {{minutes}} minutos: al volver lo verás aquí para enviarlo.',
        notKept:
          'Este navegador no nos dejó guardar lo que escribiste: cópialo antes de volver a entrar.',
        restored:
          'Recuperamos la respuesta que escribiste antes de volver a entrar. Todavía no se envía: revísala y envíala.',
      },
      resultLabel: 'Resultado de tu respuesta',
      accepted: 'Aceptaste el cambio · {{date}} {{time}}',
      acceptedFolio: 'Aceptaste el cambio · {{date}} {{time}} · Folio {{folio}}',
      rejected: 'Enviaste tu respuesta a RH.',
      rejectedCounter:
        'Enviaste tu respuesta a RH. Tu hora quedó como solicitud y la revisará quien aprueba tus cambios.',
      state: {
        expired:
          'El plazo terminó sin tu respuesta. RH puede aplicar el cambio, pero quedará marcado como no aceptado por ti.',
        accepted:
          'Aceptaste este cambio: ahora es tu registro oficial. El registro original se conserva.',
        rejected:
          'No aceptaste este cambio: tu registro se quedó como estaba y RH verá tu respuesta.',
        resolved: 'RH aplicó este cambio sin tu acuerdo. Queda marcado como en disputa.',
        justification: 'Justificación de RH: {{text}}',
        evidence: 'Evidencia: {{text}}',
        withdrawn: 'RH retiró esta propuesta. Tu registro no cambió.',
        approval: 'Tu solicitud espera la decisión de quien aprueba tus cambios.',
        requestApproved:
          'Tu solicitud se aprobó: ahora es tu registro oficial. El registro original se conserva.',
        requestRejected: 'Tu solicitud se rechazó: tu registro se quedó como estaba.',
        requestWithdrawn: 'Esta solicitud se retiró. Tu registro no cambió.',
        other: 'Este cambio ya no espera tu respuesta.',
      },
      notFound: {
        title: 'No encontramos este cambio',
        body: 'Puede que ya no exista o que no sea de tu registro. Revisa tu historial.',
      },
      failure: {
        offline:
          'No sabemos si se registró tu respuesta: no hubo conexión. Intenta de nuevo; se enviará lo mismo y no contará dos veces.',
        serverError:
          'No sabemos si se registró tu respuesta: el servidor no respondió bien. Intenta de nuevo; se enviará lo mismo y no contará dos veces.',
        reauth: 'Falta confirmar tu identidad.',
        ownRecord: 'No se registró: no puedes responder un cambio que tú propusiste.',
        forbidden: 'No se registró: no puedes responder este cambio.',
        gone: 'No se registró: este cambio ya no existe o no es de tu registro.',
        running: 'Todavía se está procesando. Intenta de nuevo en unos segundos.',
        applied:
          'Tu respuesta ya se había registrado, pero se perdió su confirmación. Mostramos el cambio al día.',
        state:
          'No se registró: este cambio ya no espera tu respuesta (cambió o venció su plazo). Mostramos el cambio al día.',
        notApplicable:
          'No se registró: el registro que agrega cae en una hora en que no trabajabas para esta empresa. Habla con RH.',
        busy: 'No se registró: otro cambio de tu registro se estaba guardando. Intenta de nuevo.',
        invalid: 'No se registró: revisa los campos marcados.',
        failed: 'No pudimos registrar tu respuesta. Intenta de nuevo.',
        alreadyOpen: 'No se registró: tu registro ya tiene otra solicitud abierta.',
        sequence:
          'No se registró: tu hora deja fuera de orden los registros de la jornada. Revisa la hora.',
        changed:
          'No se registró: la propuesta cambió desde que la abriste. Mostramos la versión al día: revísala antes de responder.',
        window: 'No se registró: ya pasó el plazo para pedir cambios. Habla con RH.',
      },
    },
    // UX-024 in the web of the worker (09 §3.2 `/mi/semana/{id}`, F-12; BLK-F1-028 part 28g-1): the versions of the weekly summary and one of them,
    // answered only by the worker (D14): "Estoy de acuerdo" or "Objetar" with at least one day (D29). Never "aceptado" by silence.
    myTimesheets: {
      intro:
        'Cada semana te entregamos un resumen de tu registro para que digas si estás de acuerdo o lo objetes. Si cambia algo de una semana, te damos una versión nueva y la anterior se conserva.',
      week: 'Semana del {{from}} al {{to}}',
      version: 'Versión {{version}}',
      status: {
        Pending: 'Espera tu respuesta',
        Acknowledged: 'Estuviste de acuerdo',
        Objected: 'Objetado',
        NoResponse: 'Sin respuesta',
        Superseded: 'Reemplazado por una versión nueva',
        other: 'En otro estado',
      },
      more: 'Ver más resúmenes',
      empty: {
        title: 'Todavía no tienes resúmenes semanales',
        body: 'Te entregamos el resumen de cada semana después de que termina. Cuando haya uno, aparecerá aquí.',
      },
    },
    myTimesheet: {
      back: 'Volver a mi resumen semanal',
      title: 'Tu semana del {{from}} al {{to}}',
      version: 'Versión {{version}} · generada el {{generated}} · entregada el {{delivered}}',
      // An instant in the display zone with its offset (`PA-028-57`).
      stamp: '{{date}} a las {{time}} ({{offset}})',
      reference:
        'Referencia técnica de esta versión (no es un comprobante de tu respuesta): {{id}}',
      // `PA-028-58` (technical recommendation of the assistant authorized by Eduardo, comment 8161503139): a neutral text, the generation said as such, never the delivery.
      updated:
        'Se actualizó el contenido de tu resumen de esa semana. Esta versión se generó el {{generated}}; las anteriores se conservan con sus respuestas y sus casos.',
      superseded: {
        title: 'Se actualizó el contenido de tu resumen de esa semana',
        body: 'Hay una versión más nueva. Esta se conserva como evidencia de lo que se te mostró, con su respuesta y su caso, y ya no se puede responder.',
        link: 'Ver la versión más nueva',
      },
      // `PA-028-57` (technical recommendation of the assistant authorized by Eduardo, comment 8161503139): only a zone of display, never "the zone of that week", which the version does not keep.
      zone: 'Mostramos las horas en la zona {{zone}}, tomada de tus jornadas registradas. Es solo una zona para mostrarlas: el resumen no guarda la zona con la que se emitió. Cada hora lleva su diferencia con UTC.',
      zoneFallback:
        'Mostramos las horas en la zona {{zone}}, la de referencia, porque no pudimos leer tus jornadas de esa semana: puede no ser la zona original de tu semana. Cada hora lleva su diferencia con UTC.',
      totals: {
        heading: 'Totales de la semana',
        worked: 'Trabajado',
        scheduled: 'Programado',
        provisional: 'Por confirmar',
        disputed: 'En disputa',
        absent:
          'El resumen todavía no incluye tiempo extra, retardos, faltas ni ausencias: no los mostramos en cero porque aún no se calculan.',
      },
      notices: {
        underReview: 'Incluye {{count}} registro en revisión.',
        underReview_other: 'Incluye {{count}} registros en revisión.',
        disputed: 'Incluye {{count}} cambio en disputa.',
        disputed_other: 'Incluye {{count}} cambios en disputa.',
        estimated:
          'Una hora con «(estimada)» se registró sin conexión y el servidor no la observó: no es una hora certificada.',
      },
      days: {
        heading: 'Tus días',
        noRecord: 'Sin registro',
        total: 'Total {{duration}}',
        range: '{{from}} a {{to}}',
        noEnd: '{{from}} a — (sin salida)',
        noStart: '— a {{to}} (sin entrada)',
        otherDate: '{{time}} del {{date}}',
        underReview: 'Registro en revisión',
        disputedChange: 'Cambio en disputa',
      },
      due: 'Responde a más tardar el {{day}} a las {{time}} ({{offset}}, mostrada en la zona {{zone}}). Si no respondes, quedará «sin respuesta»: nunca lo damos por aceptado.',
      question: '¿Estás de acuerdo con este registro?',
      actions: 'Tu respuesta',
      acknowledge: 'Sí, estoy de acuerdo',
      object: 'No, quiero objetar',
      objection: {
        heading: 'Objetar tu semana',
        legend: '¿Qué días quieres objetar?',
        // `PA-028-56` (technical recommendation of the assistant authorized by Eduardo, comment 8161503139): only the dates; no reason is asked while the API does not keep it.
        help: 'Marca al menos un día. RH revisará los días que marques; no te pedimos un motivo, porque por ahora solo se registran los días. Se abre un solo caso para RH con todos ellos y, si hace falta, RH te propone correcciones que tú aceptas o no.',
        required: 'Marca al menos un día para objetar.',
        submit: 'Enviar objeción',
        cancel: 'Cancelar',
      },
      // The term ended while an answer of the page was in doubt (comment 8162261522 of #580): never "Sin respuesta" from the browser.
      verifying: 'Pendiente de verificar',
      expiredInDoubt:
        'El plazo terminó mientras tu respuesta estaba en duda: la estamos verificando con el servidor. Si no aparece, intenta de nuevo con el mismo botón; se enviará lo mismo y no contará dos veces.',
      resultLabel: 'Resultado de tu respuesta',
      // `PA-028-59` (technical recommendation of the assistant authorized by Eduardo, comment 8161503139): no folio and no hash as a receipt; the version, the status and the time the server recorded.
      acknowledged:
        'Registramos tu respuesta: {{status}} (versión {{version}}). Abajo ves la hora que guardó el servidor.',
      objected:
        'Registramos tu objeción de {{count}} día para RH: {{status}} (versión {{version}}). Abajo ves la hora que guardó el servidor.',
      objected_other:
        'Registramos tu objeción de {{count}} días para RH: {{status}} (versión {{version}}). Abajo ves la hora que guardó el servidor.',
      readFailed:
        'Pendiente de verificar: no pudimos volver a leer el resumen, así que todavía no ves la hora que guardó el servidor. Recarga la página para verla.',
      state: {
        acknowledged: 'Estuviste de acuerdo con esta versión. El servidor lo registró el {{when}}.',
        objected:
          'Objetaste esta versión. El servidor lo registró el {{when}}. Días objetados: {{days}}.',
        noResponse:
          'Sin respuesta: el plazo terminó sin que respondieras. Nunca lo damos por aceptado.',
        other: 'Esta versión ya no espera tu respuesta.',
        case: {
          Open: 'Objeción en revisión por RH.',
          InProgress: 'Objeción en revisión por RH.',
          Resolved: 'RH ya resolvió tu objeción.',
          other: 'Tu objeción está registrada.',
        },
      },
      separator: ', ',
      notFound: {
        title: 'No encontramos este resumen',
        body: 'Puede que no exista o que no sea tuyo. Revisa tu lista de resúmenes.',
      },
      session: {
        title: 'Tu sesión terminó',
        body: 'No se envió tu respuesta: tu sesión terminó. Vuelve a entrar para continuar.',
        action: 'Volver a entrar',
      },
      failure: {
        offline:
          'No sabemos si se registró tu respuesta: no hubo conexión. Intenta de nuevo con el mismo botón; se enviará lo mismo y no contará dos veces.',
        serverError:
          'No sabemos si se registró tu respuesta: el servidor no respondió bien. Intenta de nuevo con el mismo botón; se enviará lo mismo y no contará dos veces.',
        running:
          'Tu respuesta todavía se está procesando. Intenta de nuevo en unos segundos con el mismo botón; no contará dos veces.',
        busy: 'No se registró: tu resumen de esa semana se estaba actualizando. Intenta de nuevo en unos segundos con el mismo botón.',
        applied:
          'Pendiente de verificar: esta petición ya se había procesado, pero se perdió su confirmación. La estamos verificando con el servidor al volver a leer el resumen.',
        changed:
          'No se registró: tu resumen cambió desde que lo abriste. Mostramos el resumen al día: revisa la versión más nueva antes de responder.',
        state:
          'No se registró: este resumen ya no espera tu respuesta (ya respondiste o venció el plazo). Mostramos el resumen al día.',
        forbidden: 'No se registró: no puedes responder este resumen.',
        gone: 'No se registró: este resumen ya no existe o no es tuyo.',
        invalid: 'No se registró: revisa los días que marcaste.',
        session: 'No se envió tu respuesta: tu sesión terminó.',
        failed: 'No pudimos registrar tu respuesta. Intenta de nuevo.',
      },
    },
    // UX-111 "Reportes" básicos in the web (09 UX-111, §2.4, §6; BLK-F1-032 part 32g-3): attendance (REP-005) and its matrix (REP-004), worked vs.
    // scheduled hours (REP-010) and record quality (REP-019) of 07 GET /reports/{reportCode}, with the filters in the address, the filters saved in
    // this browser and the CSV of 07 GET /reports/{reportCode}/export. A scheduled day without a punch is "Sin registro", never an absence (S3).
    // The conformity of a week for HR and managers (07 GET /timesheets, MET-046; BLK-F1-028 part 28g-2a): the counts of the week in the scope of the
    // person and the last version of each worker. A version without an answer is never shown as agreed (D14).
    timesheetProgress: {
      intro:
        'Cuántos trabajadores a tu alcance confirmaron, objetaron o no respondieron su resumen de la semana. Cada trabajador cuenta una vez, con su última versión.',
      counters: {
        title: 'La semana',
        help: 'Los porcentajes son sobre los resúmenes respondidos o vencidos. Toca un contador para filtrar la lista; los contadores no cambian con el filtro.',
        issued: 'Entregados',
        pending: 'Esperando al trabajador',
        acknowledged: 'Conformes',
        objected: 'Con objeciones',
        noResponse: 'Sin respuesta',
        anyVersion: 'Confirmados en alguna versión',
        objectedDates: 'Días objetados',
        rate: '{{rate}} de {{closed}} respondidos o vencidos',
        noBase: 'Sin respondidos ni vencidos todavía',
      },
      zone: 'Fechas y horas en la zona {{zone}}, la de referencia: no es necesariamente la zona de cada trabajador. Cada hora lleva su diferencia con UTC.',
      stamp: '{{date}} {{time}} ({{offset}})',
      list: {
        title: 'Trabajadores',
        caption: 'Resúmenes de la semana del {{from}} al {{to}}',
        filtered: 'Solo «{{label}}».',
        showAll: 'Mostrar todos',
        employee: 'Trabajador',
        version: 'Versión',
        status: 'Estado',
        delivered: 'Entrega',
        due: 'Plazo',
        case: 'Objeción',
        hasCase: 'Con caso para RH',
        noCase: '—',
        more: 'Ver más trabajadores',
        loaded: 'Se muestra {{count}} trabajador.',
        loaded_other: 'Se muestran {{count}} trabajadores.',
        moreFailed:
          'No pudimos cargar más trabajadores. Lo que ya ves sigue aquí; intenta de nuevo.',
        stale:
          'No pudimos volver a leer esta semana. Las cifras y la lista son de la última lectura que sí llegó.',
      },
      status: {
        Pending: 'Esperando al trabajador',
        Acknowledged: 'Conforme',
        Objected: 'Con objeciones',
        NoResponse: 'Sin respuesta',
        other: 'En otro estado',
      },
      // PA-028-61 (recommendation of comment 8166089565): the week is the one of the rule in force today; an empty one is not a proven absence.
      empty: {
        title: 'No encontramos resúmenes a tu alcance para la semana que empieza el {{date}}',
        body: 'Esa semana es la de la regla de inicio vigente hoy en tu empresa. Si la regla cambió, los resúmenes de esa época pueden estar en una semana que empieza otro día. También puede ser que aún no se entreguen.',
      },
      rule: 'Las semanas empiezan en {{weekday}}, según la regla vigente hoy en tu empresa. Si esa regla cambió, una semana anterior pudo empezar otro día y esta página no lo sabe.',
      unresolved: {
        title: 'No podemos ubicar esa semana sin ambigüedad',
        body: 'El {{date}} no es un primer día de semana con la regla vigente hoy en tu empresa ({{weekday}}). Pudo serlo con una regla anterior: esta página no lo puede saber, así que no la cambia por otra.',
        link: 'Ver la semana que empieza el {{date}}',
      },
      emptyFiltered: 'Ningún trabajador tiene ese estado esta semana.',
      weekLoading: 'Leyendo en qué día empieza la semana de tu empresa…',
      weekStartFailed: 'No pudimos saber en qué día empieza la semana en tu empresa.',
    },
    objectionCases: {
      title: 'Casos de objeción',
      intro:
        'Los casos que abrieron las objeciones de los trabajadores a tu alcance a su resumen semanal, del más reciente al más antiguo. Abre uno para ver quién lo tomó y cómo se cerró.',
      tabs: {
        label: 'Casos por estado',
        waiting: 'Pendientes',
        resolved: 'Resueltos',
        all: 'Todos',
      },
      empty: {
        waiting: 'No hay casos pendientes a tu alcance.',
        resolved: 'No hay casos resueltos a tu alcance.',
        all: 'No hay casos de objeción a tu alcance.',
      },
      status: {
        Open: 'Abierto',
        InProgress: 'En atención',
        Resolved: 'Resuelto',
        other: 'En otro estado',
      },
      unassigned: 'Sin asignar',
      identityUnavailable: 'Identidad no disponible',
      stamp: '{{date}} {{time}} ({{offset}})',
      zone: 'Fechas y horas en la zona {{zone}}, la de referencia: no es necesariamente la zona de cada trabajador. Cada hora lleva su diferencia con UTC.',
      list: {
        employee: 'Trabajador',
        week: 'Semana que empieza',
        dates: 'Días objetados',
        status: 'Estado',
        assignedTo: 'Lo atiende',
        openedAt: 'Abierto',
        more: 'Ver más casos',
        loaded: 'Se muestra {{count}} caso.',
        loaded_other: 'Se muestran {{count}} casos.',
        moreFailed: 'No pudimos cargar más casos. Lo que ya ves sigue aquí; intenta de nuevo.',
        refreshFailed:
          'No pudimos actualizar los casos. Lo que ves puede estar desactualizado; intenta de nuevo.',
      },
      detail: {
        back: 'Volver a los casos de objeción',
        title: 'Caso de objeción de {{name}}',
        notFound: 'No encontramos ese caso a tu alcance.',
        refreshFailed:
          'No pudimos actualizar el caso. Lo que ves puede estar desactualizado; intenta de nuevo.',
        resolvedAt: 'Cerrado',
        version: 'Versión objetada',
        versionObjected: 'Versión {{version}}, objetada',
        versionSuperseded: 'Versión {{version}}, reemplazada por una versión nueva',
        history: 'Lo que ha pasado con el caso',
        opening: 'El caso se abrió con la objeción del trabajador el {{opened}}.',
        partial:
          'Se muestran las {{count}} acciones más recientes; hay anteriores que no aparecen aquí.',
        noTransitions: 'Nadie de RH ha tomado el caso todavía.',
      },
      actions: {
        title: 'Atender el caso',
        assign: 'Tomar el caso',
        takeOver: 'Otra persona de RH lo atiende. Si lo tomas, pasa a ti.',
        mine: 'Tú lo atiendes.',
        explanation: 'Explicación para el trabajador',
        explanationHint:
          'Di por qué el registro no necesita cambios. El trabajador recibe esta explicación cuando pide acceso a sus datos.',
        counter: '{{count}} de {{max}} caracteres',
        missing: 'Escribe la explicación antes de cerrar el caso.',
        tooLong: 'La explicación tiene más caracteres de los permitidos.',
        corrections:
          'Cerrar con correcciones estará disponible cuando las correcciones se puedan ligar al caso.',
        resolve: 'Cerrar sin cambios en el registro',
        retry: 'Enviar otra vez la misma solicitud',
        uncertain:
          'No supimos si tu solicitud se guardó. Hasta saberlo no puedes hacer otra cosa con este caso: envía otra vez la misma solicitud (no se hará dos veces) o espera a que el caso muestre el cambio.',
        uncertainResolve:
          'No supimos si tu cierre se guardó. Para saberlo, envía otra vez la misma solicitud (no se hará dos veces); ver el caso cerrado no lo confirma, porque otra persona de RH pudo cerrarlo. Hasta entonces no puedes hacer otra cosa con este caso.',
        running:
          'Tu solicitud todavía se está procesando. Envíala otra vez en unos segundos: es la misma y no se hará dos veces.',
        reading: 'Leyendo el caso como quedó antes de ofrecerte otra acción.',
        suspended:
          'Otra lectura negó el acceso. Espera a que este caso se vuelva a leer con tu acceso vigente para enviar otra vez la misma solicitud.',
        notice: {
          assigned: 'Tomaste el caso.',
          resolved: 'Cerraste el caso.',
          applied: 'Tu solicitud anterior ya se había aplicado.',
          reconciled: 'El caso ya muestra el cambio de tu solicitud anterior.',
          unconfirmed:
            'Una solicitud anterior sobre este caso quedó sin confirmar cuando se perdió el acceso. Pudo aplicarse o no: revisa el caso como está ahora antes de actuar.',
          conflictOfInterest: 'No puedes tomar ni cerrar el caso de tu propia objeción.',
          stale: 'El caso cambió y ya no permite eso. Te mostramos cómo está ahora.',
          busy: 'Otro cambio de esta semana del trabajador estaba en curso. Intenta de nuevo.',
          invalid: 'Revisa la explicación: debe tener texto válido y no más de 1,000 caracteres.',
        },
      },
      transition: {
        Assigned: 'Lo tomó',
        NoChangeNeeded: 'Lo cerró sin cambios en el registro',
        CorrectionsResolved: 'Lo cerró con correcciones',
        other: 'Otra acción',
        actor: 'Quién: {{name}}',
      },
      explanation: {
        label: 'Explicación del cierre',
        suppressed: 'La explicación se borró al terminar su plazo de conservación.',
        missing:
          'La explicación de este cierre no está disponible: los datos están incompletos. Repórtalo a soporte.',
      },
    },
    reports: {
      title: 'Reportes',
      intro:
        'Asistencia, horas trabajadas contra las programadas y calidad del registro de las personas de tu alcance. El reporte y los filtros quedan en la dirección de la página, para volver a ella o compartirla con quien tenga el mismo alcance.',
      choice: {
        legend: 'Qué reporte ver',
        report: 'Reporte',
        reports: {
          attendance: 'Asistencia',
          workedVsScheduled: 'Horas trabajadas vs. programadas',
          recordQuality: 'Calidad y defendibilidad del registro',
        },
        view: 'Vista',
        views: {
          summary: 'Resumen',
          matrix: 'Matriz por persona y día',
        },
        period: 'Tipo de periodo',
        periods: {
          day: 'Día',
          week: 'Semana',
          month: 'Mes',
        },
        split: 'Desglose',
        splits: {
          none: 'Todo el periodo',
          day: 'Por día',
          week: 'Por semana',
        },
        groupBy: 'Agrupar por',
        groups: {
          none: 'Sin agrupar',
          employer: 'Razón social',
          workSite: 'Centro de trabajo',
          department: 'Área',
          team: 'Equipo',
          manager: 'Jefe',
          employee: 'Persona',
        },
        weekLoading: 'Leyendo en qué día empieza la semana de tu empresa…',
        weekFailed: 'No pudimos saber en qué día empieza la semana de tu empresa.',
      },
      filters: {
        employer: 'Razón social',
        workSite: 'Centro de trabajo',
        department: 'Área',
        team: 'Equipo',
        workMode: 'Modalidad',
        workModes: {
          onSite: 'Presencial',
          remote: 'Remoto',
          field: 'Campo',
        },
        unknownOption: 'La unidad elegida',
        catalogNote:
          'Las listas muestran las unidades de toda la empresa; una unidad fuera de tu alcance da un reporte vacío.',
        hiddenScope:
          'Este reporte está filtrado por una unidad de la organización cuyo nombre no puedes ver.',
        loadingOptions: 'Cargando las unidades de la organización…',
        optionsFailed:
          'No pudimos cargar las unidades de la organización. Puedes filtrar por modalidad.',
        clear: 'Limpiar filtros',
      },
      saved: {
        title: 'Filtros guardados',
        help: 'Guarda el reporte y los filtros elegidos con un nombre para volver a usarlos. Se guardan solo en este navegador y para tu usuario; el periodo no se guarda, así que cada vez muestran el periodo actual.',
        name: 'Nombre del filtro',
        save: 'Guardar filtros',
        nameRequired: 'Escribe un nombre para el filtro.',
        full: 'Ya tienes {{count}} filtros guardados. Borra uno para guardar otro.',
        none: 'Aún no tienes filtros guardados.',
        apply: 'Aplicar',
        applyName: 'Aplicar el filtro «{{name}}»',
        remove: 'Borrar',
        removeName: 'Borrar el filtro «{{name}}»',
        saved: 'Guardamos el filtro «{{name}}».',
        replaced: 'Actualizamos el filtro «{{name}}».',
        applied: 'Aplicamos el filtro «{{name}}».',
        removed: 'Borramos el filtro «{{name}}».',
        unavailable:
          'Este navegador no permite guardar filtros (por ejemplo, en una ventana privada). Puedes guardar la dirección de la página en tus favoritos.',
        failed: 'No pudimos guardar el filtro en este navegador.',
      },
      result: {
        range: 'Del {{from}} al {{to}}',
        day: 'El {{date}}',
        untilToday: 'hasta hoy',
        asOf: 'calculado a las {{time}}',
        definitions: 'Definiciones {{version}}',
        provisional:
          'Incluye {{value}} día provisional: puede cambiar mientras su jornada no cierre.',
        provisional_other:
          'Incluye {{value}} días provisionales: pueden cambiar mientras sus jornadas no cierren.',
        disputed: 'Incluye {{value}} día en disputa.',
        disputed_other: 'Incluye {{value}} días en disputa.',
        notices: 'Avisos del reporte',
        // The notices of 07 GET /reports/{reportCode}: what the report cannot tell yet (S3). One this web does not know yet is left out.
        notice: {
          AuthorizedAbsencesNotRecorded:
            'Las ausencias autorizadas aún no se registran: un día programado sin marcaje aparece como «Sin registro».',
          AuthorizedOvertimeNotRecorded:
            'Las horas extra autorizadas aún no se registran: la diferencia es lo trabajado menos lo programado.',
          EnforceabilityNotEvaluated:
            'Aún no evaluamos la exigibilidad del convenio en cada razón social.',
        },
        totals: 'Totales del periodo',
        workers: 'Personas',
        workerDays: 'Días-trabajador',
        rateDetail: '{{numerator}} de {{denominator}}',
        detail: 'Detalle',
        caption: '{{report}}, del {{from}} al {{to}}',
        group: 'Grupo',
        periodColumn: 'Periodo',
        allScope: 'Todo tu alcance',
        noGroup: {
          employer: 'Sin razón social',
          workSite: 'Sin centro de trabajo',
          department: 'Sin área',
          team: 'Sin equipo',
          manager: 'Sin jefe',
          employee: 'Sin persona',
        },
        noName: 'Nombre no disponible',
        noValue: 'Sin dato',
        unavailable: 'No disponible',
        shown: 'Mostrando {{shown}} de {{value}} fila.',
        shown_other: 'Mostrando {{shown}} de {{value}} filas.',
        more: 'Cargar más filas',
        moreFailed: 'No pudimos cargar más filas. Intenta de nuevo.',
        // The result of a change of the report or its filters, said once it arrives (WCAG 4.1.3): the focus stays on the control that changed it.
        ready: 'Reporte listo: {{value}} fila.',
        ready_other: 'Reporte listo: {{value}} filas.',
        empty: {
          title: 'No hay datos para este periodo y estos filtros.',
          body: 'Prueba con otro periodo o quita algún filtro.',
        },
        notFound: {
          title: 'No encontramos alguno de los filtros',
          body: 'La unidad elegida ya no existe en tu empresa. Limpia los filtros para ver todo tu alcance.',
        },
        tooLarge: {
          title: 'El reporte es demasiado grande',
          body: 'Pasa de 10,000 filas. Acota el periodo, los filtros o la agrupación.',
        },
      },
      // The metrics of met/v1 on the screen, with the words of the CSV of part 32e-1. A metric without a source is not shown (S2).
      metrics: {
        scheduledDays: 'Días programados',
        expectedDays: 'Días esperados',
        attendanceRate: 'Tasa de asistencia',
        daysWithoutRecord: 'Días sin registro',
        workedDayRate: 'Tasa de días trabajados',
        orphanDays: 'Días con marcajes huérfanos',
        orphanRate: 'Tasa de huérfanos',
        scheduledHours: 'Horas programadas',
        expectedHours: 'Horas esperadas',
        workedHours: 'Horas trabajadas',
        differenceHours: 'Diferencia (trabajadas menos programadas)',
        provisionalHours: 'Horas provisionales',
        disputedHours: 'Horas en disputa',
        hoursPerWorkedDay: 'Horas por día trabajado',
        incompleteWorkdays: 'Jornadas incompletas',
        incompleteRate: 'Tasa de jornadas incompletas',
        overdueIncomplete: 'Jornadas incompletas vencidas',
        validRate: 'Tasa de marcajes válidos',
        underReviewRate: 'Tasa de marcajes en revisión',
        correctedWorkdayRate: 'Tasa de jornadas corregidas',
        disputedWorkdays: 'Jornadas en disputa',
        disputedRate: 'Tasa de jornadas en disputa',
        disputedMinutes: 'Tiempo en disputa',
        agreementRate: 'Tasa de convenio aceptado',
        withoutAgreement: 'Sin convenio',
        pendingReacceptance: 'Pendientes de reaceptación',
      },
      // REP-004: the status of each person on each day as icon + abbreviation + word (RNF-014), the same words and abbreviations as the CSV of
      // part 32e-1.
      matrix: {
        caption: 'Estado de cada persona en cada día, del {{from}} al {{to}}',
        person: 'Persona',
        counts: 'Días por estado',
        countItem: '{{status}}: {{value}}',
        attendanceRate: 'Asistencia',
        legend: 'Leyenda',
        statuses: {
          Attended: 'Asistió',
          Incomplete: 'Incompleta',
          UnderReview: 'En revisión',
          WithoutRecord: 'Sin registro',
          Pending: 'Pendiente',
          Rest: 'Descanso',
          Holiday: 'Festivo',
          Remote: 'Remoto',
          NoSchedule: 'Sin horario',
          Exempt: 'Exento',
          NotInForce: 'No vigente',
        },
        abbreviations: {
          Attended: 'A',
          Incomplete: 'I',
          UnderReview: '?',
          WithoutRecord: 'SR',
          Pending: '…',
          Rest: 'D',
          Holiday: 'Fe',
          Remote: 'Rm',
          NoSchedule: 'SH',
          Exempt: 'Ex',
          NotInForce: '—',
        },
        marks: {
          provisional: 'Provisional',
          corrected: 'Corregido',
          disputed: 'En disputa',
          workedOff: 'Trabajó en un día sin programar',
        },
        marksLegend: 'Marcas',
        columns: {
          title: 'Totales por fecha',
          caption: 'Programados, presentes y sin registro de cada fecha',
          date: 'Fecha',
          scheduled: 'Programados',
          present: 'Presentes',
          withoutRecord: 'Sin registro',
        },
      },
      // REP-019: the work sites under 95 % of accepted agreements at the cut of the totals, with their workers without one (07, part 32d-2).
      highlights: {
        title: 'Centros con menos de 95 % de convenio aceptado',
        cut: 'Al corte del {{date}}.',
        none: 'Ningún centro de tu alcance está por debajo de 95 % de convenio aceptado.',
        noName: 'Centro sin nombre disponible',
        rate: 'Convenio aceptado: {{value}}',
        rateNoValue: 'Convenio aceptado: sin dato',
        without: '{{value}} persona sin convenio aceptado',
        without_other: '{{value}} personas sin convenio aceptado',
        reasons: {
          AgreementBelowThreshold: 'Menos de 95 % de convenio aceptado',
        },
        workers: 'Personas sin convenio aceptado en {{site}}',
        statuses: {
          WithoutAgreement: 'Sin convenio',
          Declined: 'Rechazó el convenio',
          PendingReacceptance: 'Pendiente de volver a aceptar',
          unknown: 'Sin dato',
        },
        partial:
          'Se muestran {{shown}} de {{total}} personas: la lista llega hasta 200 personas entre todos los centros. El CSV de calidad del registro no lista personas.',
        noWorkerName: 'Nombre no disponible',
      },
      export: {
        button: 'Exportar CSV',
        busy: 'Exportando…',
        help: 'El reporte con el periodo y los filtros elegidos, con todas sus filas, en un archivo CSV que abre una hoja de cálculo. Hasta 10,000 filas aquí; uno más grande se genera en segundo plano.',
        done: 'Descargamos {{name}}.',
        // 05 §8.3, 07 §2.2 (x-reauth): the CSV of a report needs a recent authentication; the sign-in comes back here with the same filters.
        reauth: {
          title: 'Confirma tu identidad para exportar',
          body: 'Exportar un reporte pide que hayas iniciado sesión hace poco. Confirma tu identidad y vuelve a esta página.',
          expired:
            'Exportar un reporte pide que hayas iniciado sesión hace poco, así que no se descargó nada. Confirma tu identidad y vuelve a esta página, con los mismos filtros, para exportarlo.',
        },
        // 09 UX-111 "> 10,000 filas → segundo plano" (RF-REP-012, D54; 07 POST /exports/reports, BLK-F1-032 part 32i-2): the same report with every row in
        // the queue of exports, once the person asks for it. No notice is promised: N-29 is not connected yet (PREGUNTA ABIERTA 9 of the note of 32).
        background: {
          title: 'El reporte es demasiado grande para descargarlo aquí',
          body: 'Pasa de 10,000 filas. Podemos generarlo en segundo plano, con todas sus filas, y dejarlo en el centro de descargas. También puedes acotar el periodo, los filtros o la agrupación y volver a exportar.',
          button: 'Generar en segundo plano',
          busy: 'Pidiendo el reporte…',
          // BLK-F1-032 part 32j-2: the XLSX keeps numbers and dates as such (09 §6.6), and only the background gives it (07).
          format: {
            legend: 'Formato del archivo',
            csv: 'CSV',
            xlsx: 'XLSX (Excel)',
          },
          done: {
            title: 'Pedimos tu reporte',
            body: 'Se genera en segundo plano con el periodo y los filtros elegidos. Búscalo en el centro de descargas: ahí verás cuándo está listo y lo descargarás. El archivo se conserva 7 días.',
            status: 'Estado',
            link: 'Seguirlo en el centro de descargas',
          },
          // 05 §8.3, 07 §2.2: asking for it needs a recent authentication too; the sign-in comes back here with the same filters.
          reauth: {
            title: 'Confirma tu identidad para generarlo',
            body: 'Generar un reporte en segundo plano pide que hayas iniciado sesión hace poco. Confirma tu identidad y vuelve a esta página.',
            expired:
              'Generar un reporte en segundo plano pide que hayas iniciado sesión hace poco, así que no se pidió nada. Confirma tu identidad y vuelve a esta página, con los mismos filtros, para pedirlo.',
          },
          optionNotAvailable: {
            title: 'Este reporte todavía no se genera en segundo plano',
            body: 'Una de sus opciones aún no está disponible para los archivos en segundo plano. No se pidió nada: cambia la vista o acota el reporte para descargarlo aquí.',
          },
          forbidden: {
            title: 'Sin permiso para exportar',
            body: 'No tienes permiso para generar este reporte en segundo plano. No se pidió nada. Si crees que es un error, habla con RH.',
          },
          notFound: {
            title: 'No encontramos el reporte o uno de sus filtros',
            body: 'El reporte o una de las unidades del filtro ya no está disponible para ti. No se pidió nada: revisa los filtros y vuelve a intentarlo.',
          },
          conflict: {
            title: 'Esta solicitud ya está en camino',
            body: 'La enviaste hace un momento y todavía se procesa. Espera unos segundos y vuelve a intentarlo: no se pide dos veces.',
          },
          applied: {
            title: 'Tu reporte quizá ya quedó pedido',
            body: 'Recibimos esta solicitud, pero se perdió su respuesta. Búscalo en el centro de descargas antes de pedirlo otra vez.',
            link: 'Ir al centro de descargas',
          },
          rateLimited: {
            title: 'Llegaste al límite de exportaciones',
            body: 'Tu organización pidió muchas exportaciones en la última hora o ya tiene varias en curso. No se pidió nada: vuelve a intentarlo en {{seconds}} segundos.',
            bodyNoTime:
              'Tu organización pidió muchas exportaciones en la última hora o ya tiene varias en curso. No se pidió nada: espera unos minutos y vuelve a intentarlo.',
          },
          offline: {
            title: 'Sin conexión',
            body: 'No sabemos si la solicitud llegó. Vuelve a intentarlo cuando tengas conexión: si ya había llegado, no se pide dos veces.',
          },
          failed: {
            title: 'No pudimos pedir el reporte',
            body: 'Vuelve a intentarlo: si la solicitud ya había llegado, no se pide dos veces.',
          },
        },
        rateLimited: {
          title: 'Espera un momento',
          body: 'Se pidieron muchos reportes seguidos. Vuelve a intentarlo en {{seconds}} segundos.',
          bodyNoTime: 'Se pidieron muchos reportes seguidos. Vuelve a intentarlo en un momento.',
        },
        offline: {
          title: 'Sin conexión',
          body: 'No pudimos exportar el reporte. Revisa tu conexión e intenta de nuevo.',
        },
        forbidden: {
          title: 'Sin permiso para exportar',
          body: 'No tienes permiso para exportar este reporte. Si crees que es un error, habla con RH.',
        },
        failed: {
          title: 'No pudimos exportar el reporte',
          body: 'Intenta de nuevo.',
        },
      },
    },
    // UX-010 in the web of the worker, minimal until BLK-F1-007 brings the portal: the state of the day, the next punch and today's punches.
    punch: {
      title: 'Registrar mi jornada',
      offShift: 'Fuera de jornada',
      workingSince: 'Trabajando desde {{time}}',
      onBreakSince: 'En comida desde {{time}}',
      methodHint: 'Desde este navegador',
      recorded: 'Listo: {{type}} a las {{time}}.',
      // 09 §1 principle 3 and UX-012 (RF-MAR-001 CA2, D18): a punch recorded "en revisión" says so, why in plain words (the category of RN-143, never
      // the method or the signal) and that it counts meanwhile. SUPUESTO: the words of each category; 09 gives only the example of the zone.
      recordedUnderReview: 'Registrado — en revisión: {{type}} a las {{time}}.',
      underReviewReason: {
        locationNotVerified: 'No pudimos confirmar dónde estabas.',
        timeNotVerified: 'No pudimos confirmar la hora de tu dispositivo.',
        deviceNotVerified: 'No pudimos confirmar tu dispositivo.',
        identityNotVerified: 'No pudimos confirmar que eras tú.',
        outOfSequence: 'Este registro no sigue el orden de tu día.',
        manualReview: 'RH lo revisará.',
      },
      underReviewCounts: 'Cuenta para tu jornada mientras se revisa. No tienes que hacer nada.',
      // 09 UX-004 in the web (RF-VER-001; BLK-F1-010 part 10h-1): said before the browser asks, only when the rule of the day reads the location.
      locationIntro: {
        geofence:
          'Al registrar, tu navegador te pedirá tu ubicación. La usamos solo en ese momento para confirmar que estás en la zona de tu centro. No te seguimos durante el día.',
        freeLocation:
          'Al registrar, tu navegador te pedirá tu ubicación. La usamos solo en ese momento para dejar constancia de dónde registraste. No te seguimos durante el día.',
      },
      locating: 'Buscando tu ubicación…',
      // RF-VER-001 CA3: the punch went without the location (D18: never lost), why it is needed and how to give it next time.
      locationMissing: {
        denied:
          'Tu navegador no compartió tu ubicación, así que el registro se envió sin ella. Para la próxima, permite la ubicación de este sitio en la configuración del navegador.',
        unavailable:
          'No pudimos obtener tu ubicación a tiempo, así que el registro se envió sin ella. Revisa que la ubicación de tu equipo esté encendida.',
      },
      // The other channels the rule of the day allows (`channel`, joined with "o"); none, no sentence: a channel the rule does not allow is refused.
      locationElsewhere: 'También puedes registrar {{how}}.',
      locationWhy: {
        geofence: 'Tu empresa pide confirmar que registras en la zona de tu centro.',
        freeLocation: 'Tu empresa pide dejar constancia de dónde registras.',
      },
      // RN-023: the same type again within the window, not sent (UX-010: "Ya registraste tu entrada a las 08:57").
      alreadyRecorded: {
        clockIn: 'Ya registraste tu entrada a las {{time}}.',
        clockOut: 'Ya registraste tu salida a las {{time}}.',
        breakStart: 'Ya registraste el inicio de tu comida a las {{time}}.',
        breakEnd: 'Ya registraste el fin de tu comida a las {{time}}.',
      },
      lost: 'No supimos si tu registro llegó. Vuelve a tocar el botón: si ya había llegado, no se duplicará.',
      rejected: 'No se registró. Si vuelve a pasar, habla con RH.',
      // 09 F-02 "Cuenta no activa" (RF-MAR-001 CA3): no labour relation in force on the day (409 PunchNotRecorded).
      notActive: 'Tu cuenta no está activa. Habla con RH.',
      // RF-VER-010 CA1 (409 PunchNotRecorded, reason ChannelNotAllowed): the rule of the day does not offer the browser. The text of the API says where
      // to punch instead; this one is only for an answer without it.
      channelNotAllowed:
        'Hoy no puedes registrar desde la web. Usa el kiosco o la app, según te indique tu empresa.',
      // 09 F-02 and RF-VER-011 ("Un canal no permitido no ofrece el botón"): the rule of the day, read before any tap (GET /me/punch-context), does not
      // offer the browser, so there is no button and the worker is told where to punch (RF-VER-010 CA1: "En tu centro se marca en kiosco").
      whereToPunch: {
        onSite: 'En tu centro se marca {{how}}, no desde la web.',
        remote: 'En teletrabajo se marca {{how}}, no desde la web.',
        field: 'En campo se marca {{how}}, no desde la web.',
      },
      // Each channel of a rule as the end of that sentence; several are joined with "o".
      channel: {
        app: 'desde la app',
        kiosk: 'en el kiosco',
        supervisorAssisted: 'con tu supervisor',
      },
      stateError: 'No pudimos cargar tu estado de hoy.',
      todayTitle: 'Tus registros de hoy',
      todayEmpty: 'Todavía no registras nada hoy.',
      todayError: 'No pudimos cargar tus registros de hoy.',
      // UX-010 `[WT]`: the web keeps no queue offline, so without a network the button is disabled and says to use the app.
      offline: 'Sin conexión. Usa la app para registrar sin internet.',
      // 09 §3.2: the rule of the day asks for a QR or a photo, which a browser does not take.
      captureRequired: 'Desde la computadora no puedes registrar. Usa la app o el kiosco.',
      // UX-010 2 (the context of the day) and 7 (the last punch, whatever the day, and its receipt).
      remoteToday: 'Hoy trabajas desde casa.',
      last: 'Último registro: {{type}} {{time}} · {{status}} · Folio {{folio}}',
      // A state the web does not know yet is not named rather than called valid (07 PunchStatus is closed today).
      lastWithoutStatus: 'Último registro: {{type}} {{time}} · Folio {{folio}}',
      showReceipt: 'Ver comprobante',
    },
    // UX-121, minimal (BLK-F1-001): the versions of the catalogue, a new draft and its two approvals.
    regulatory: {
      title: 'Catálogo normativo',
      intro:
        'Las versiones de los parámetros legales y de los días de descanso obligatorio. Una versión entra en vigor solo cuando la aprueban dos personas distintas de quien la creó y se publica.',
      newVersion: 'Nueva versión',
      list: {
        title: 'Versiones',
        caption: 'Versiones del catálogo normativo con su estado',
        code: 'Código',
        description: 'Descripción',
        status: 'Estado',
        parameters: 'Parámetros',
        holidays: 'Días de descanso',
      },
      empty: {
        title: 'Todavía no hay versiones del catálogo',
        body: 'Crea la primera con «Nueva versión».',
      },
      detail: {
        title: 'Versión {{code}}',
        heading: 'Detalle de la versión',
        none: 'Elige una versión de la lista para ver sus parámetros y aprobarla.',
        notFound: 'Esa versión no existe. Elige otra de la lista.',
        sourceRef: 'Fuente legal',
        author: 'Autoría',
        authorSelf: 'La creaste tú',
        authorOther: 'Otra persona',
        authorSeed: 'Carga inicial del sistema',
        approvals: 'Aprobaciones',
        approvalsCount: '{{approved}} de 2',
        publishedAt: 'Publicada',
        parametersTitle: 'Parámetros',
        parametersCaption: 'Parámetros de la versión {{code}}',
        key: 'Clave',
        value: 'Valor',
        validity: 'Vigencia',
        validFrom: 'Desde el {{from}}',
        validRange: 'Del {{from}} al {{last}}',
        level: 'Nivel',
        levels: {
          F: 'Fijo',
          M: 'Mínimo',
          S: 'STPS pendiente',
          I: 'Informativo',
        },
        legalBasis: 'Fundamento',
        rowSource: 'Fuente',
        holidaysTitle: 'Días de descanso obligatorio',
        holidaysCaption: 'Días de descanso de la versión {{code}}',
        holidaysEmpty: 'Esta versión no trae días de descanso.',
        parametersEmpty: 'Esta versión no trae parámetros.',
        date: 'Fecha',
        holidayKey: 'Clave',
        scope: 'Alcance',
        national: 'Nacional',
        stateElection: 'Elección local de la entidad {{state}}',
        approve: 'Aprobar',
        publish: 'Publicar',
        approved: 'Aprobaste la versión {{code}}.',
        published: 'Publicaste la versión {{code}}: aplica en las fechas de sus parámetros.',
        youAreAuthor: 'Creaste esta versión: la aprueban otras dos personas.',
        youApproved: 'Ya aprobaste esta versión: falta la aprobación de otra persona.',
        conflict:
          'No puedes aprobar esta versión: la aprueban dos personas distintas de quien la creó.',
        stale: 'La versión cambió mientras la revisabas. La volvimos a cargar; revísala de nuevo.',
      },
      form: {
        title: 'Nueva versión del catálogo',
        intro:
          'Se guarda como borrador. Entra en vigor cuando dos personas distintas de ti la aprueban y se publica. Una versión publicada no cambia: una corrección es otra versión con otro código.',
        code: 'Código',
        codeHelp: 'Mayúsculas, dígitos y guiones; por ejemplo, LFT-2027-01.',
        codeError: 'Escribe de 1 a 64 mayúsculas, dígitos o guiones, empezando con letra o dígito.',
        codeTaken: 'Ya existe una versión con ese código. Usa otro.',
        description: 'Descripción',
        descriptionError: 'Escribe una descripción de 1 a 400 caracteres.',
        sourceRef: 'Fuente legal',
        sourceRefHelp: 'La publicación que respalda el cambio: el DOF, su fecha y el artículo.',
        sourceRefError: 'Escribe la fuente legal, de 1 a 400 caracteres.',
        content: 'Parámetros y días de descanso (JSON)',
        contentHelp:
          'Un objeto con «parameters» y «holidays», cada fila en el formato de 01 §5: clave, valor, vigencia, nivel, fundamento y fuente.',
        contentError: 'Escribe un objeto JSON con al menos un parámetro o un día de descanso.',
        submit: 'Guardar borrador',
        cancel: 'Cancelar',
      },
    },
    // UX-095 (BLK-F1-004, BLK-F2-003 part 3m-3): the templates of schedule and a new one of any kind written in the web (days with split segments and
    // their breaks, flexible or without a schedule) with the warnings of the LFT.
    schedules: {
      title: 'Horarios',
      intro:
        'Las plantillas de horario de tu organización. Una plantilla en uso no se edita: un cambio es una versión nueva desde su fecha de inicio.',
      newSchedule: 'Nuevo horario',
      created: 'Guardaste el horario {{code}}.',
      assignCreated: 'Asignar este horario',
      versioned: 'Guardaste la versión {{number}} del horario {{code}}, vigente desde el {{date}}.',
      tabs: {
        label: 'Secciones de horarios',
        templates: 'Plantillas',
        rotations: 'Rotaciones',
        assignments: 'Asignaciones',
        overrides: 'Cambios de turno',
      },
      list: {
        title: 'Plantillas',
        caption: 'Plantillas de horario con su tipo, su horario, su jornada y sus horas por semana',
        code: 'Clave',
        name: 'Nombre',
        kind: 'Tipo',
        schedule: 'Horario',
        workdayType: 'Jornada',
        weekly: 'Horas por semana',
        validFrom: 'Vigente desde',
        warnings: 'Con advertencias aceptadas',
        noWorkday: 'Sin jornada',
        more: 'Ver más horarios',
        actions: 'Acciones',
        newVersion: 'Nueva versión',
        newVersionLabel: 'Nueva versión del horario {{code}}',
      },
      kinds: {
        Fixed: 'Fijo',
        WeeklyVariable: 'Semanal variable',
        Flexible: 'Flexible',
        Unscheduled: 'Sin horario',
      },
      workdayTypes: {
        Day: 'Diurna',
        Night: 'Nocturna',
        Mixed: 'Mixta',
      },
      empty: {
        title: 'Todavía no hay plantillas de horario',
        body: 'Crea la primera con «Nuevo horario».',
      },
      days: {
        Mon: 'Lunes',
        Tue: 'Martes',
        Wed: 'Miércoles',
        Thu: 'Jueves',
        Fri: 'Viernes',
        Sat: 'Sábado',
        Sun: 'Domingo',
      },
      // The days inside a sentence ("de lunes a viernes").
      dayNames: {
        Mon: 'lunes',
        Tue: 'martes',
        Wed: 'miércoles',
        Thu: 'jueves',
        Fri: 'viernes',
        Sat: 'sábado',
        Sun: 'domingo',
      },
      // The types of a break of a template (RN-026).
      breakTypes: {
        Meal: 'Comida',
        Rest: 'Descanso',
        Personal: 'Personal',
        Lactation: 'Lactancia',
        UncountedTravel: 'Traslado que no cuenta como tiempo trabajado',
      },
      // The schedule of a template in the list, read from the definition of its last version as the API gives it.
      summary: {
        days: '{{days}}, {{hours}}',
        split: 'Partido: {{schedule}}',
        separator: '; ',
        range: '{{from}} a {{to}}',
        comma: ', ',
        and: ' y ',
        band: 'Banda de entrada de {{start}} a {{end}}',
        core: 'horas núcleo de {{start}} a {{end}}',
        daily: '{{duration}} al día',
        weekly: '{{duration}} a la semana',
        none: 'Sin días ni horas programados',
        unknown: 'Definición no disponible',
      },
      form: {
        title: 'Nuevo horario',
        intro:
          'Elige el tipo de horario y escribe sus días, sus horas y sus pausas. Al guardar se calculan la jornada (diurna, nocturna o mixta) y las horas por semana con los parámetros legales vigentes.',
        code: 'Clave',
        codeHelp: 'Mayúsculas, dígitos, - o _; por ejemplo, OFICINA-9-18.',
        codeError: 'Escribe de 1 a 32 mayúsculas, dígitos, - o _, empezando con letra o dígito.',
        codeTaken: 'Ya existe una plantilla con esa clave. Usa otra.',
        name: 'Nombre',
        nameError: 'Escribe un nombre de 1 a 200 caracteres.',
        validFrom: 'Vigente desde',
        validFromHelp: 'El primer día en que aplica.',
        validFromError: 'Elige el día en que empieza a aplicar.',
        validFromServer:
          'Elige otro día: en esa fecha el catálogo normativo no tiene vigentes los parámetros legales que clasifican y revisan la jornada.',
        kind: {
          legend: 'Tipo de horario',
          days: 'Por días y horas',
          daysHelp:
            'Cada día trabajado con sus tramos. Si todos tienen los mismos tramos y pausas, la plantilla es fija; si no, es semanal variable.',
          flexible: 'Flexible',
          flexibleHelp: 'Una banda de entrada y unas horas objetivo por día o por semana.',
          unscheduled: 'Sin horario',
          unscheduledHelp:
            'Sin días ni horas: se registran las entradas y las salidas y se calculan las horas trabajadas, sin retardos, salidas anticipadas ni faltas automáticas.',
          serverError:
            'El tipo de horario no corresponde a lo que escribiste. Revisa el tipo, los días y las horas, y vuelve a guardar.',
        },
        week: {
          title: 'Días y horas',
          caption: 'Tramos de cada día de la semana',
          help: 'Para un horario partido, agrega un tramo al día. Cada tramo empieza a la hora en que termina el anterior o después.',
          day: 'Día',
          works: 'Trabaja',
          segments: 'Tramos',
          continuous: 'Jornada continua',
          worksLabel: '{{day}}, trabaja',
          startLabel: '{{day}}, inicio',
          endLabel: '{{day}}, fin',
          segmentStartLabel: '{{day}}, inicio del tramo {{number}}',
          segmentEndLabel: '{{day}}, fin del tramo {{number}}',
          continuousLabel: '{{day}}, jornada continua',
          continuousHelp:
            'Marca la jornada continua de los días que la tienen: se revisa contra el descanso mínimo del art. 63 con los parámetros legales vigentes.',
          addSegment: 'Agregar tramo',
          addSegmentLabel: 'Agregar tramo al {{day}}',
          removeSegment: 'Quitar',
          removeSegmentLabel: 'Quitar el tramo {{number}} del {{day}}',
          copy: 'Usar el horario del {{day}} en los demás días trabajados',
          noneError: 'Marca al menos un día trabajado.',
          timeError: '{{day}}: escribe la hora de inicio y la de fin de cada tramo.',
          sameError: '{{day}}: cada tramo termina a una hora distinta de la que empieza.',
          spanError:
            '{{day}}: los tramos duran a lo más 24 horas desde el inicio del primero, y cada uno empieza a la hora en que termina el anterior o después.',
          overlapError:
            '{{day}}: su horario se cruza con el de otro día. Ajusta los tramos para que no se encimen.',
          breaksError: '{{day}}: lleva a lo más {{max}} pausas.',
          kindFixed: 'Tipo: fijo, con los mismos tramos y pausas cada día trabajado.',
          kindWeekly: 'Tipo: semanal variable, con tramos o pausas distintos según el día.',
        },
        breaks: {
          legend: 'Pausas',
          help: 'La comida y los descansos del horario: la ventana en la que se toman, cuánto duran, si cuentan como tiempo trabajado y si se registra su inicio y su fin.',
          same: 'Las mismas pausas todos los días trabajados',
          sameHelp:
            'Desmárcala para dar a cada día sus propias pausas. Si la vuelves a marcar, todos los días toman las del primer día trabajado.',
          flexHelp: 'Las pausas son las mismas cada día trabajado.',
          dayLegend: 'Pausas del {{day}}',
          none: 'Sin pausas.',
          item: 'Pausa {{number}}',
          type: 'Tipo',
          from: 'Desde',
          to: 'Hasta',
          minutes: 'Duración (minutos)',
          computable: 'Cuenta como tiempo trabajado',
          punchRequired: 'Se registra su inicio y su fin',
          add: 'Agregar pausa',
          addLabel: 'Agregar pausa al {{day}}',
          remove: 'Quitar',
          removeLabel: 'Quitar la pausa {{number}}',
          removeDayLabel: 'Quitar la pausa {{number}} del {{day}}',
          typeError: 'Elige el tipo de la pausa.',
          otherError: 'Revisa los datos de esta pausa.',
          timeError: 'Escribe la hora de inicio y la de fin de la ventana.',
          outsideError: 'La ventana queda fuera de los tramos del día.',
          outsideDaysError: 'La ventana queda fuera de los tramos de {{days}}.',
          minutesError: 'Escribe una duración de 1 a {{max}} minutos, lo que dura la ventana.',
          minutesAnyError: 'Escribe una duración de 1 minuto a lo que dura la ventana.',
          lactationError:
            'La pausa de lactancia siempre cuenta como tiempo trabajado (art. 170 fr. IV).',
          flexError:
            'Las pausas que no cuentan como tiempo trabajado, más el objetivo diario si lo hay, suman a lo más 24 horas.',
        },
        flex: {
          band: 'Banda de entrada',
          bandHelp: 'De qué hora a qué hora se puede entrar.',
          bandStart: 'Inicio de la banda de entrada',
          bandEnd: 'Fin de la banda de entrada',
          core: 'Con horas núcleo',
          coreHelp:
            'Las horas en que hay que estar presente. Empiezan dentro de la banda de entrada.',
          coreStart: 'Inicio de las horas núcleo',
          coreEnd: 'Fin de las horas núcleo',
          target: 'Horas objetivo',
          daily: 'Por día trabajado',
          weekly: 'Por semana',
          hours: 'Horas',
          minutes: 'Minutos',
          days: 'Días que se trabajan',
          bandStartError: 'Escribe la hora en que se abre la banda de entrada.',
          bandEndError:
            'Escribe la hora en que se cierra la banda de entrada, distinta de la que se abre.',
          coreStartError:
            'Escribe la hora de inicio de las horas núcleo, dentro de la banda de entrada.',
          coreEndError: 'Escribe la hora de fin de las horas núcleo, distinta de la de inicio.',
          dailyError:
            'Escribe un objetivo de 1 minuto a 24 horas por día, con los minutos de 0 a 59.',
          weeklyError:
            'Escribe un objetivo de 1 minuto a 168 horas por semana, con los minutos de 0 a 59.',
          daysError: 'Marca al menos un día que se trabaja.',
        },
        warnings: {
          title: 'El horario excede lo que permite la LFT',
          body: 'Revisa las advertencias. Si las aceptas, quedan registradas en la versión junto con quién las aceptó.',
          accept: 'Guardar con estas advertencias',
        },
        forbidden: {
          title: 'No puedes crear plantillas de horario',
          body: 'Solo quien tiene alcance sobre toda la organización crea plantillas de horario. Puedes consultarlas.',
        },
        unknown: {
          title: 'No sabemos si se guardó la plantilla',
          body: 'Se perdió la respuesta del servidor. Vuelve a guardarla: con los mismos datos no se guarda dos veces.',
        },
        // 409 Conflict of the same Idempotency-Key (07 §1.4): with Retry-After its first save is still running; without it, it was done and its answer lost.
        running: {
          title: 'La plantilla todavía se está guardando',
          body: 'La enviaste hace un momento y todavía se procesa. Espera unos segundos y vuelve a guardarla: con los mismos datos no se guarda dos veces.',
        },
        applied: {
          body: 'La plantilla ya se había guardado, pero se perdió su respuesta. Búscala por su clave en la lista de horarios.',
          link: 'Ir a los horarios',
        },
        submit: 'Guardar horario',
        cancel: 'Cancelar',
      },
      // A new version of a template in use, from its first day (RF-TUR-001 CA2; BLK-F2-003 part 3m-4).
      version: {
        title: 'Nueva versión del horario {{code}}',
        intro:
          'Una plantilla en uso no se edita: escribe cómo queda desde una fecha y se guarda como una versión nueva. El formulario empieza con la última versión, que se conserva en el historial y aplica hasta el día anterior al de la nueva.',
        scope:
          'Desde ese día, las asignaciones de esta plantilla toman la versión nueva. Las rotaciones y los cambios de turno siguen con el turno de la versión que nombran.',
        name: 'Nombre',
        kind: 'Tipo',
        last: 'Última versión',
        lastValue: 'Versión {{number}}, desde el {{date}}',
        schedule: 'Horario',
        validFrom: 'Vigente desde',
        validFromHelp:
          'El primer día en que aplica la versión nueva, posterior al {{date}}: el primer día de la versión {{number}}.',
        validFromError: 'Elige el día en que empieza a aplicar la versión nueva.',
        afterError:
          'Elige un día posterior al {{date}}, el primer día de la versión {{number}}: el historial no se reescribe.',
        conflictError:
          'La plantilla ya tiene una versión que empieza ese día o después. Vuelve a leerla y elige un día posterior al de su última versión.',
        kindFixed:
          'Tipo: fijo, con los mismos tramos y pausas cada día trabajado. Una versión nueva no cambia el tipo de la plantilla.',
        kindFixedDiffers:
          'Tipo: fijo. Para guardar la versión, cada día trabajado lleva los mismos tramos y pausas.',
        kindWeekly: 'Tipo: semanal variable. Una versión nueva no cambia el tipo de la plantilla.',
        notFixedError:
          'Esta plantilla es fija: cada día trabajado lleva los mismos tramos y pausas. Iguala los días, o crea una plantilla semanal variable con «Nuevo horario».',
        unscheduled:
          'Una plantilla sin horario no tiene días ni horas que cambiar, así que no lleva versiones nuevas.',
        unknownKind: 'Esta página todavía no escribe versiones de las plantillas de este tipo.',
        unreadable:
          'No pudimos leer la última versión de esta plantilla, así que la versión nueva no puede empezar desde ella.',
        notFound: 'Esa plantilla de horario no existe.',
        back: 'Volver a los horarios',
        submit: 'Guardar versión',
        cancel: 'Cancelar',
        changed:
          'Otra versión de la plantilla se guardó antes que esta, así que no se guardó la que enviaste. Puede ser de otra persona, o tuya si se perdió la respuesta de un guardado anterior. Vuelve a leerla: el formulario empieza otra vez desde su última versión; repite tus cambios si aún hacen falta.',
        reload: 'Volver a leer la plantilla',
        renewed:
          'La plantilla tiene una versión más reciente que la que leíste: la versión {{number}}, desde el {{date}}. Si es la que guardaste, ya está en el historial. El formulario empieza ahora desde ella.',
        forbidden: {
          title: 'No puedes agregar versiones a las plantillas de horario',
          body: 'Solo quien tiene alcance sobre toda la organización agrega versiones a las plantillas de horario. Puedes consultarlas.',
        },
        removed: {
          title: 'La plantilla ya no existe',
          body: 'Vuelve a la lista de horarios.',
        },
        minors: {
          title: 'Esta versión no se puede guardar',
          body: 'Le programaría a un trabajador menor de edad al que se asigna la plantilla lo que prohíben los artículos 177 y 178 de la LFT, como trabajar en domingo o en un día de descanso obligatorio, horas extra o una jornada más larga que la de su edad. No es una advertencia que se pueda aceptar: cambia el horario o la fecha.',
        },
        // 409 Conflict of the same Idempotency-Key (07 §1.4): with Retry-After its first save is still running; without it, it was done and its answer lost.
        running: {
          title: 'La versión todavía se está guardando',
          body: 'La enviaste hace un momento y todavía se procesa. Espera unos segundos y vuelve a guardarla: con los mismos datos no se guarda dos veces.',
        },
        applied: {
          title: 'La versión ya se había guardado',
          body: 'Se guardó, pero se perdió su respuesta, así que volvemos a leer la plantilla: el formulario empieza desde su última versión, ya en el historial.',
        },
        unknown: {
          title: 'No sabemos si se guardó la versión',
          body: 'Se perdió la respuesta del servidor. Vuelve a guardarla: con los mismos datos no se guarda dos veces.',
        },
      },
      assignments: {
        intro:
          'Qué plantilla aplica a quién y desde cuándo. Si a una persona le aplican varias el mismo día, gana la más específica: trabajador, equipo, centro de trabajo, razón social y, al final, toda la organización.',
        newAssignment: 'Nueva asignación',
        assigned: 'Asignaste el horario {{code}} a {{target}}.',
        ended: 'Terminaste la asignación del horario {{code}}. Su último día es el {{date}}.',
        endedRotation:
          'Terminaste la asignación de la rotación, cuadrilla {{crew}}. Su último día es el {{date}}.',
        wholeTenant: 'toda la organización',
        list: {
          caption: 'Asignaciones de horario con su destino, su plantilla y su vigencia',
          level: 'Aplica a',
          target: 'Destino',
          schedule: 'Plantilla',
          from: 'Desde',
          to: 'Último día',
          noEnd: 'Sin fin',
          actions: 'Acciones',
          end: 'Terminar',
          endLabel: 'Terminar la asignación de {{schedule}} a {{target}}',
          more: 'Ver más asignaciones',
          unknownTarget: 'Nombre no disponible',
          unknownSchedule: 'Plantilla no disponible',
          rotation: 'Rotación, cuadrilla {{crew}}',
        },
        levels: {
          Tenant: 'Toda la organización',
          Employer: 'Razón social',
          WorkSite: 'Centro de trabajo',
          Team: 'Equipo',
          Employee: 'Trabajador',
          PolicyGroup: 'Grupo de políticas',
        },
        empty: {
          title: 'Todavía no hay horarios asignados',
          body: 'Asigna una plantilla con «Nueva asignación».',
        },
        form: {
          title: 'Nueva asignación',
          intro:
            'Elige a quién aplica la plantilla y desde qué día. Una asignación no se edita: si cambia, se termina y se crea otra.',
          level: 'Aplica a',
          target: 'Destino',
          targetPlaceholder: 'Elige una opción',
          targetError: 'Elige a quién aplica.',
          search: 'Buscar trabajador',
          searchHelp:
            'Escribe el inicio del nombre o de un apellido, o el número de empleado completo.',
          results: 'Trabajadores encontrados',
          noResults: 'No hay trabajadores activos con ese nombre o número.',
          employee: '{{name}}, número {{number}}',
          schedule: 'Plantilla',
          scheduleError: 'Elige una plantilla.',
          validFrom: 'Vigente desde',
          validFromError: 'Elige el primer día en que aplica.',
          lastDay: 'Último día',
          lastDayHelp: 'Opcional. Déjalo vacío si no tiene fin.',
          lastDayError: 'El último día no puede ser anterior al primero.',
          submit: 'Asignar horario',
          cancel: 'Cancelar',
          overlap: {
            title: 'Ese destino ya tiene un horario en esas fechas',
            body: 'Termina la asignación actual desde la lista antes de asignar otra.',
          },
          busy: {
            title: 'Otro cambio está en curso',
            body: 'Alguien más está cambiando las asignaciones de ese destino. Vuelve a intentarlo en unos segundos.',
          },
          minors: {
            title: 'Este horario no se puede asignar a ese destino',
            body: 'Le programaría a un trabajador menor de edad lo que prohíben los artículos 177 y 178 de la LFT, como trabajar en domingo o en un día de descanso obligatorio u horas extra. No se guardó: elige otro horario, otras fechas u otro destino.',
          },
          forbidden: {
            title: 'No puedes asignar horarios',
            body: 'Solo quien tiene alcance sobre toda la organización asigna horarios. Puedes consultarlos.',
          },
          notFound: {
            title: 'El destino o la plantilla ya no existen',
            body: 'Vuelve a elegirlos.',
          },
          // No answer or a 5xx (07 §1.4; BLK-F2-003 part 3m-7): the API may have saved it.
          unknown: {
            title: 'No sabemos si se guardó la asignación',
            body: 'Se perdió la respuesta del servidor. Vuelve a asignarla: con los mismos datos no se guarda dos veces.',
          },
          // 409 Conflict of the same Idempotency-Key (07 §1.4): with Retry-After its first save is still running; without it, it was done and its answer
          // lost.
          running: {
            title: 'La asignación todavía se está guardando',
            body: 'La enviaste hace un momento y todavía se procesa. Espera unos segundos y vuelve a asignarla: con los mismos datos no se guarda dos veces.',
          },
          applied: {
            body: 'La asignación ya se había guardado, pero se perdió su respuesta. Está en la lista de asignaciones.',
            link: 'Ir a las asignaciones',
          },
        },
        end: {
          title: 'Terminar asignación',
          intro:
            'La asignación deja de aplicar después del último día. Lo que ya aplicó no cambia, y el historial se conserva.',
          summary: 'Asignación de {{schedule}} a {{target}}, desde el {{from}}.',
          currentEnd: 'Hoy termina el {{date}}.',
          lastDay: 'Último día con este horario',
          lastDayError: 'Elige un último día desde el {{from}}.',
          conflict:
            'Una asignación solo se termina antes: elige un último día desde su inicio y antes de su último día actual.',
          submit: 'Terminar asignación',
          cancel: 'Cancelar',
          notFound: 'Esa asignación no existe.',
          forbidden: {
            title: 'No puedes terminar asignaciones',
            body: 'Solo quien tiene alcance sobre toda la organización termina asignaciones. Puedes consultarlas.',
          },
          // No answer or a 5xx (07 §1.4; BLK-F2-003 part 3m-7): the API may have ended it. The page reads the assignment again, so its end shows above.
          unknown: {
            title: 'No sabemos si se terminó la asignación',
            body: 'Se perdió la respuesta del servidor. Vuelve a terminarla: con el mismo último día no se termina dos veces.',
          },
          // 409 Conflict of the same Idempotency-Key (07 §1.4): with Retry-After the first end is still running; without it, it was done and its answer lost.
          running: {
            title: 'La asignación todavía se está terminando',
            body: 'La enviaste hace un momento y todavía se procesa. Espera unos segundos y vuelve a terminarla: con el mismo último día no se termina dos veces.',
          },
          applied: {
            body: 'La asignación ya se había terminado, pero se perdió su respuesta. Volvimos a leerla: arriba está el día en que termina.',
            link: 'Ir a las asignaciones',
          },
        },
      },
      // UX-095, rotations (BLK-F2-003 part 3m-1): a cycle of days of shift or rest from an anchor, followed by crews with an offset (RN-042).
      rotations: {
        intro:
          'Las rotaciones de tu organización: un ciclo de días de turno o descanso que se repite desde su fecha ancla. Cada cuadrilla lo sigue con su desfase. El ciclo guardado no cambia: a una rotación solo se le agregan cuadrillas.',
        newRotation: 'Nueva rotación',
        created:
          'Guardaste la rotación {{name}}. Asígnala a quienes la siguen con «Asignar» en cada cuadrilla.',
        saved: 'Guardaste los cambios de la rotación {{name}}.',
        statuses: {
          Active: 'Activa',
          Inactive: 'Inactiva',
        },
        list: {
          caption: 'Rotaciones con su ciclo, su fecha ancla, sus cuadrillas y su estado',
          name: 'Nombre',
          cycle: 'Días del ciclo',
          anchor: 'Fecha ancla',
          crews: 'Cuadrillas',
          status: 'Estado',
          crew: '{{code}} (desfase {{offset}})',
          warnings: 'Con advertencias aceptadas',
          more: 'Ver más rotaciones',
        },
        empty: {
          title: 'Todavía no hay rotaciones',
          body: 'Crea la primera con «Nueva rotación».',
        },
        shift: {
          rest: 'Descanso',
          hours: '{{start}} a {{end}}',
          join: ' y ',
          day: '{{day}}, {{hours}}',
          template: '{{code}} · {{name}}',
          named: '{{code}} · {{shift}}',
          otherVersion: '{{day}} de una versión anterior de su plantilla',
        },
        preview: {
          title: 'Vista previa de 4 semanas',
          help: 'El día del ciclo que sigue cada cuadrilla, según su desfase. Es solo una vista previa: el horario de cada persona toma también sus descansos semanales, los festivos y los cambios de turno por fecha.',
          from: 'Ver desde',
          fromHelp: 'El primer día de la vista previa. Si lo dejas vacío, es la fecha ancla.',
          waiting:
            'La vista previa aparece cuando hay fecha ancla, un turno o descanso en cada día del ciclo y al menos una cuadrilla con su desfase.',
          caption: 'Turno de cada cuadrilla por fecha, desde el {{date}}',
          date: 'Fecha',
          crew: 'Cuadrilla {{code}}',
          day: '{{day}} {{date}}',
          position: 'Día {{number}}',
        },
        detail: {
          anchor: 'Fecha ancla',
          length: 'Días del ciclo',
          status: 'Estado',
          cycle: 'Ciclo',
          dayNumber: 'Día {{number}}',
          unreadable: 'No se pudo leer el ciclo de esta rotación.',
          crews: 'Cuadrillas',
          crewsCaption:
            'Cuadrillas con su desfase y el día del ciclo en que están en la fecha ancla',
          code: 'Clave',
          offset: 'Desfase (días)',
          onAnchor: 'En la fecha ancla',
          actions: 'Acciones',
          assign: 'Asignar',
          assignLabel: 'Asignar la cuadrilla {{code}}',
          inactive: 'Está inactiva: no se asigna de nuevo, y sus asignaciones siguen.',
          warnings: 'Advertencias aceptadas al guardarla',
          edit: 'Editar rotación',
          back: 'Volver a las rotaciones',
          notFound: 'Esa rotación no existe.',
        },
        form: {
          newTitle: 'Nueva rotación',
          editTitle: 'Rotación {{name}}',
          intro:
            'Elige la fecha ancla, el turno o descanso de cada día del ciclo y las cuadrillas que lo siguen. Al guardar se revisan los límites de la LFT de los próximos 60 días con los parámetros legales vigentes.',
          editIntro:
            'Cambia el nombre o el estado, o agrega cuadrillas. El ciclo y el desfase de una cuadrilla guardada no cambian porque reescribirían los días de quien la sigue: un ciclo distinto es una rotación nueva.',
          name: 'Nombre',
          nameError: 'Escribe un nombre de 1 a 200 caracteres.',
          anchor: 'Fecha ancla',
          anchorHelp: 'El día 1 del ciclo para una cuadrilla sin desfase.',
          anchorError: 'Elige la fecha ancla.',
          status: 'Estado',
          statusHelp: 'Una rotación inactiva no se asigna de nuevo, y sus asignaciones siguen.',
          cycle: {
            legend: 'Ciclo',
            help: 'Para cada día del ciclo, elige un turno de una plantilla fija o semanal variable activa, o descanso. El día 1 es el de la fecha ancla.',
            caption: 'Turno o descanso de cada día del ciclo',
            day: 'Día del ciclo',
            shift: 'Turno o descanso',
            actions: 'Acciones',
            dayNumber: 'Día {{number}}',
            choiceLabel: 'Día {{number}} del ciclo',
            placeholder: 'Elige un turno o descanso',
            add: 'Agregar día',
            addHelp: 'El día nuevo copia el turno o descanso del último.',
            remove: 'Quitar',
            removeLabel: 'Quitar el día {{number}} del ciclo',
            length: 'Días del ciclo: {{count}}.',
            choiceError: 'Día {{number}}: elige un turno o descanso.',
            lengthError: 'El ciclo lleva de 2 a 366 días.',
            shiftError: 'El ciclo necesita al menos un turno.',
            noShifts:
              'No hay plantillas fijas o semanales variables activas con días de trabajo. Crea una en Plantillas para elegir sus turnos.',
            serverDay: 'Día {{number}}: {{message}}',
          },
          crews: {
            legend: 'Cuadrillas',
            help: 'Cada cuadrilla sigue el ciclo adelantada por su desfase: con desfase 7, en la fecha ancla está en el día 8 del ciclo.',
            code: 'Clave',
            offset: 'Desfase (días)',
            actions: 'Acciones',
            codeLabel: 'Cuadrilla {{number}}, clave',
            offsetLabel: 'Cuadrilla {{number}}, desfase',
            saved: 'Guardada',
            add: 'Agregar cuadrilla',
            remove: 'Quitar',
            removeLabel: 'Quitar la cuadrilla {{number}}',
            countError: 'Una rotación lleva de 1 a 100 cuadrillas.',
            codeError:
              'Cuadrilla {{number}}: escribe de 1 a 16 mayúsculas, dígitos o _, empezando con letra o dígito.',
            duplicateError: 'Cuadrilla {{number}}: esa clave ya está en la rotación.',
            offsetError: 'Cuadrilla {{number}}: escribe un desfase de 0 a {{max}} días.',
            immutable:
              'Una cuadrilla guardada no se quita ni cambia su desfase. Vuelve a leer la rotación y agrega solo cuadrillas nuevas.',
          },
          warnings: {
            title: 'La rotación excede lo que permite la LFT',
            body: 'Revisa las advertencias. Si las aceptas, quedan registradas junto con quién las aceptó.',
            accept: 'Guardar con estas advertencias',
          },
          changed:
            'La rotación cambió desde que la abriste. Vuelve a leerla y repite tu cambio sobre lo guardado.',
          reload: 'Volver a leer la rotación',
          notFound: 'Esa rotación no existe.',
          shiftGone: {
            title: 'Un turno elegido ya no existe',
            body: 'Vuelve a elegir los turnos del ciclo.',
          },
          forbidden: {
            title: 'No puedes crear ni cambiar rotaciones',
            body: 'Solo quien tiene alcance sobre toda la organización crea o cambia rotaciones. Puedes consultarlas.',
          },
          // No answer or a 5xx to a new rotation (07 §1.4; BLK-F2-003 part 3m-7): the API may have saved it.
          unknown: {
            title: 'No sabemos si se guardó la rotación',
            body: 'Se perdió la respuesta del servidor. Vuelve a guardarla: con los mismos datos no se guarda dos veces.',
          },
          // 409 Conflict of the same Idempotency-Key of a new rotation (07 §1.4): with Retry-After its first save is still running; without it, it was
          // done and its answer lost.
          running: {
            title: 'La rotación todavía se está guardando',
            body: 'La enviaste hace un momento y todavía se procesa. Espera unos segundos y vuelve a guardarla: con los mismos datos no se guarda dos veces.',
          },
          applied: {
            body: 'La rotación ya se había guardado, pero se perdió su respuesta. Búscala por su nombre en la lista de rotaciones.',
            link: 'Ir a las rotaciones',
          },
          submit: 'Guardar rotación',
          cancel: 'Cancelar',
        },
        assignment: {
          what: 'Qué se asigna',
          template: 'Una plantilla',
          rotation: 'Una rotación',
          rotationField: 'Rotación',
          crew: 'Cuadrilla',
          crewHelp: 'El desfase de la cuadrilla dice en qué día del ciclo está quien la sigue.',
          crewOption: '{{code}} (desfase {{offset}})',
          rotationError: 'Elige una rotación activa.',
          crewError: 'Elige una cuadrilla de la rotación.',
          assigned: 'Asignaste la rotación {{name}}, cuadrilla {{crew}}, a {{target}}.',
          notFound: {
            title: 'La rotación, la cuadrilla o el destino ya no existen',
            body: 'Vuelve a elegirlos.',
          },
          warnings: {
            title: 'La rotación excede lo que permite la LFT en este destino',
            body: 'Revisa las advertencias, que van desde el primer día de la asignación. Si las aceptas, quedan registradas junto con quién las aceptó.',
            accept: 'Asignar con estas advertencias',
          },
        },
      },
      // UX-095, changes of shift by date (BLK-F2-003 part 3m-2): what a worker has scheduled on one day instead of what their assignment says (RN-040,
      // step 1), and the designation of a holiday to be worked (art. 75).
      overrides: {
        intro:
          'Un cambio de turno reemplaza, solo en un día, lo que la asignación le programa a un trabajador: un turno de una plantilla o descanso. Busca al trabajador para ver sus cambios.',
        newOverride: 'Nuevo cambio de turno',
        saved: 'Guardaste el cambio de turno de {{name}} del {{date}}.',
        list: {
          title: 'Cambios de turno de {{name}}',
          caption:
            'Cambios de turno de {{name}} por fecha, con lo que se programa, el festivo designado y el motivo',
          date: 'Fecha',
          shift: 'Turno o descanso',
          holiday: 'Festivo',
          reason: 'Motivo',
          day: '{{day}} {{date}}',
          designated: 'Designado para laborarlo (art. 75)',
          noReason: 'Sin motivo',
          unreadable: 'No se pudo leer',
          unavailable: '{{day}} (plantilla no disponible)',
          loadingShift: '{{day}} (cargando la plantilla…)',
          more: 'Ver más cambios',
          filters: 'Fechas',
          from: 'Desde',
          to: 'Hasta',
          filtersHelp: 'Opcional. Sin fechas, se muestran todos sus cambios.',
          dateError: 'Escribe una fecha válida.',
          rangeError: 'La fecha final no puede ser anterior a la inicial.',
          notFound: {
            title: 'Ese trabajador no existe o no está en tu alcance',
            body: 'Busca a otro trabajador.',
          },
          forbidden: {
            title: 'No puedes ver los cambios de turno',
            body: 'Tu rol no permite consultar los cambios de turno de los trabajadores.',
          },
        },
        empty: {
          title: 'Sin cambios de turno',
          body: 'Registra uno con «Nuevo cambio de turno».',
        },
        form: {
          title: 'Nuevo cambio de turno',
          intro:
            'Elige al trabajador, el día y lo que se le programa ese día: un turno o descanso. El cambio aplica solo ese día y gana a su asignación. Al guardar se revisan los límites de la LFT con los parámetros legales de ese día.',
          worker: 'Trabajador',
          workerError: 'Busca y elige al trabajador.',
          date: 'Día',
          dateError: 'Elige el día del cambio.',
          shift: 'Turno o descanso',
          shiftHelp:
            'Un turno de una plantilla fija o semanal variable activa, o descanso. Puede ser el turno de otro día de la semana: el del lunes también se puede trabajar un miércoles.',
          shiftPlaceholder: 'Elige un turno o descanso',
          shiftError: 'Elige un turno o descanso.',
          noShifts:
            'No hay plantillas fijas o semanales variables activas con días de trabajo. Crea una en Plantillas para elegir sus turnos; descanso sí se puede programar.',
          designation: 'Designar el festivo para laborarlo (art. 75)',
          designationHelp:
            'Márcalo si ese día es de descanso obligatorio para el trabajador y debe laborarlo. Un turno en un festivo lo necesita.',
          reason: 'Motivo',
          reasonHelp:
            'Opcional, en una línea. Lo ve quien consulta los cambios del trabajador: no escribas datos de salud ni otros datos personales.',
          reasonError: 'Escribe el motivo en una línea de hasta 200 caracteres, o déjalo vacío.',
          server: {
            workdayDate:
              'Ese día no se puede cambiar: elige uno en que el trabajador tenga relación laboral y adscripción vigentes, y que el catálogo normativo cubra.',
            shift:
              'Ese turno ya no se puede usar: su plantilla está inactiva o ya no es fija ni semanal variable. Elige otro turno o descanso.',
            shiftDay:
              'La plantilla ya no trabaja ese día de la semana. Elige otro turno o descanso.',
            holiday:
              'Ese día es festivo para el trabajador: para programarle un turno, márcalo como designado para laborarlo (art. 75), o programa descanso.',
            notHoliday: 'Ese día no es festivo para el trabajador: quita la designación.',
            duplicate:
              'El trabajador ya tiene un cambio de turno ese día: revísalo en la lista de sus cambios o elige otro día.',
          },
          warnings: {
            title: 'El cambio excede lo que permite la LFT',
            body: 'Revisa las advertencias. Si las aceptas, quedan registradas en la bitácora junto con quién las aceptó.',
            accept: 'Guardar con estas advertencias',
          },
          minors: {
            title: 'Este cambio no se puede guardar',
            body: 'Le programaría a un trabajador menor de edad lo que prohíben los artículos 177 y 178 de la LFT, como trabajar en domingo o en un día de descanso obligatorio, horas extra o una jornada más larga que la de su edad. No es una advertencia que se pueda aceptar: elige otro turno, descanso u otro día.',
          },
          notFound: {
            title: 'No encontramos al trabajador o el turno',
            body: 'Puede que el trabajador ya no esté en tu alcance o que la plantilla del turno ya no exista. Vuelve a elegirlos.',
          },
          forbidden: {
            title: 'No puedes cambiar turnos',
            body: 'Tu rol no permite cambiar el turno de los trabajadores.',
          },
          unknown: {
            title: 'No sabemos si se guardó el cambio',
            body: 'Se perdió la respuesta del servidor. Vuelve a guardarlo: con los mismos datos no se guarda dos veces.',
          },
          // 409 Conflict of the same Idempotency-Key (07 §1.4): with Retry-After its first save is still running; without it, it was done and its answer
          // lost.
          running: {
            title: 'El cambio todavía se está guardando',
            body: 'Lo enviaste hace un momento y todavía se procesa. Espera unos segundos y vuelve a guardarlo: con los mismos datos no se guarda dos veces.',
          },
          applied: {
            body: 'El cambio de turno ya se había guardado, pero se perdió su respuesta. Está en la lista de cambios del trabajador.',
            link: 'Ver sus cambios de turno',
          },
          submit: 'Guardar cambio de turno',
          cancel: 'Cancelar',
        },
      },
    },
    // UX-096, partial (BLK-F1-005): the rules of verification of the tenant, by mode of the day.
    policies: {
      title: 'Políticas',
      intro:
        'Las reglas de verificación dicen desde dónde se marca y qué se comprueba en cada modalidad del día. Una regla se aplica como valor de política a la organización, una razón social, un centro, un grupo o un trabajador.',
      newRule: 'Nueva regla',
      saved: 'Guardaste la regla {{name}}.',
      warnings: {
        title: 'La regla pide la zona donde no hay una activa',
        withoutZone:
          '{{name}} no tiene una zona activa: ahí la ubicación no tiene con qué compararse y el registro queda en revisión, salvo que pase otro método de su fila.',
        zones: 'Ver sus zonas',
        zonesLabel: 'Ver las zonas de {{name}}',
      },
      modes: {
        OnSite: 'Presencial',
        Remote: 'Teletrabajo',
        Field: 'En campo',
      },
      channels: {
        App: 'App',
        Kiosk: 'Kiosco',
        Web: 'Web',
      },
      methods: {
        RotatingQr: 'QR del kiosco',
        Geofence: 'Ubicación en la zona del centro',
        FreeLocation: 'Ubicación libre',
        WebIp: 'Red permitida (IP)',
        SelfieEvidence: 'Foto de evidencia',
      },
      list: {
        caption: 'Reglas de verificación con sus canales por modalidad',
        name: 'Nombre',
        version: 'Versión',
        status: 'Estado',
        edit: 'Editar',
        editRule: 'Editar {{name}}',
        noMethod: 'sin método',
        more: 'Cargar más',
      },
      statuses: {
        Active: 'Activa',
        Inactive: 'Inactiva',
      },
      empty: {
        title: 'Todavía no hay reglas',
        body: 'Sin reglas, todos usan la regla por defecto: presencial desde la app con QR o zona del centro, teletrabajo desde la web o la app, y en campo desde la app con ubicación.',
      },
      // 05 §8.3, 07 §2.2: saving a rule asks for a recent authentication; the sign-in comes back here and the form starts again.
      reauth: {
        title: 'Confirma tu identidad para guardar',
        body: 'Guardar una regla de verificación pide que hayas iniciado sesión hace poco. Confirma tu identidad antes de capturar: al volver, el formulario empieza de nuevo.',
        expired:
          'Tu confirmación de identidad venció mientras capturabas. Confírmala de nuevo y vuelve a guardar.',
        action: 'Confirmar mi identidad',
      },
      form: {
        newTitle: 'Nueva regla de verificación',
        editTitle: 'Editar {{name}}',
        intro:
          'Para cada modalidad elige los canales y los métodos. Dentro de una fila basta con uno de los métodos («o»); se piden todas las filas («y»). Una modalidad sin filas no pide ningún método.',
        name: 'Nombre',
        nameError: 'Escribe un nombre de 1 a 100 caracteres.',
        nameTaken: 'Ya hay una regla con ese nombre. Elige otro.',
        channels: 'Canales permitidos',
        channelsError:
          'Elige al menos un canal: sin canales nadie podría marcar en esta modalidad.',
        methods: 'Métodos',
        row: 'Fila {{number}}: basta con uno de estos',
        rowError: 'Elige al menos un método en cada fila, o quita la fila.',
        addRow: 'Agregar fila («y»)',
        maxRows: 'Una modalidad pide como máximo {{count}} filas.',
        removeRow: 'Quitar la fila {{number}}',
        noRows: 'No pide ningún método.',
        variants:
          'Los marcajes de {{types}} tienen métodos propios en esta modalidad; se conservan al guardar.',
        punchTypes: {
          ClockIn: 'entrada',
          ClockOut: 'salida',
          BreakStart: 'inicio de comida',
          BreakEnd: 'fin de comida',
        },
        failure:
          'Si una verificación falla, el marcaje queda «En revisión» y cuenta mientras se revisa: nunca se descarta (D18).',
        submit: 'Guardar regla',
        cancel: 'Cancelar',
        changed:
          'Alguien cambió esta regla mientras la editabas, así que no se guardó lo tuyo. Abre la versión actual y vuelve a hacer tus cambios.',
        reload: 'Abrir la versión actual',
        notFound: 'Esa regla no existe.',
      },
      tabs: {
        label: 'Secciones de Políticas',
        rules: 'Reglas de verificación',
        groups: 'Grupos',
        effective: 'Política efectiva',
      },
      // RF-ADM-012, RN-220: the groups of policies, with the priority that settles two groups of a worker that set the same key.
      groups: {
        intro:
          'Un grupo reúne trabajadores para darles valores de política una sola vez. Si un trabajador está en dos grupos que fijan la misma clave, gana el de mayor prioridad.',
        newGroup: 'Nuevo grupo',
        created: 'Creaste el grupo {{name}}.',
        saved: 'Guardaste el grupo {{name}}.',
        list: {
          caption: 'Grupos de políticas con su prioridad',
          name: 'Nombre',
          priority: 'Prioridad',
          membership: 'Membresía',
          status: 'Estado',
          members: 'Miembros',
          membersOf: 'Miembros de {{name}}',
          edit: 'Editar',
          editGroup: 'Editar {{name}}',
          more: 'Cargar más',
        },
        membershipModes: {
          Manual: 'Uno por uno',
        },
        statuses: {
          Active: 'Activo',
          Inactive: 'Inactivo',
        },
        empty: {
          title: 'Todavía no hay grupos',
          body: 'Sin grupos, cada trabajador toma sus valores de la organización, su razón social, su centro o su equipo.',
        },
        form: {
          newTitle: 'Nuevo grupo de políticas',
          editTitle: 'Editar {{name}}',
          intro: 'Los miembros se agregan uno por uno después de crear el grupo.',
          name: 'Nombre',
          nameError: 'Escribe un nombre de 1 a 200 caracteres.',
          nameTaken: 'Ya hay un grupo con ese nombre. Elige otro.',
          priority: 'Prioridad',
          priorityHelp:
            'De 0 a 1000. Entre dos grupos de un trabajador que fijan la misma clave, gana el de mayor prioridad; con la misma prioridad el resultado queda marcado como ambiguo.',
          priorityError: 'Escribe un número entero de 0 a 1000.',
          submit: 'Guardar grupo',
          cancel: 'Cancelar',
          changed:
            'Alguien cambió este grupo mientras lo editabas, así que no se guardó lo tuyo. Abre la versión actual y vuelve a hacer tus cambios.',
          reload: 'Abrir la versión actual',
          notFound: 'Ese grupo no existe.',
          // RF-ADM-012 CA1: the change of priority says whom it reaches today and asks to confirm.
          impact: {
            title: 'Confirma el cambio de prioridad',
            body: 'Este cambio afecta a {{employees}} trabajador: el miembro del grupo hoy.',
            body_other:
              'Este cambio afecta a {{employees}} trabajadores: los miembros del grupo hoy.',
            none: 'Hoy el grupo no tiene miembros: el cambio no afecta a nadie todavía.',
            confirm: 'Guardar de todos modos',
            back: 'Seguir editando',
          },
        },
      },
      // A worker found by name or number (only the summaries of the list of workers).
      workerSearch: {
        search: 'Buscar trabajador',
        searchHelp: 'Escribe el inicio de su nombre o apellido, o su número de empleado completo.',
        results: 'Trabajadores encontrados',
        employee: '{{name}}, número {{number}}',
        noResults: 'Nadie coincide con la búsqueda.',
      },
      // UX-096, partial: "Ver política efectiva de…" (RN-220, RF-ADM-012 CA2).
      effective: {
        intro:
          'Busca a un trabajador para ver el valor de cada clave de las políticas en un día y de dónde viene: la plataforma, la ley, la organización o el nivel que lo fija.',
        date: 'Día',
        dateError: 'Elige un día.',
        policy: 'Política',
        allPolicies: 'Todas',
        heading: 'Política de {{name}} el {{date}}',
        policies: {
          Attendance: 'Asistencia',
          Verification: 'Verificación',
          Overtime: 'Horas extra',
          Vacation: 'Vacaciones',
          Correction: 'Correcciones',
          Approval: 'Aprobaciones',
          Travel: 'Viajes',
          PayPeriod: 'Periodo de pago',
          Reports: 'Reportes',
        },
        list: {
          caption: 'Política efectiva de {{name}}, clave por clave con su origen',
          policy: 'Política',
          key: 'Clave',
          value: 'Valor',
          origin: 'Origen',
          note: 'Nota',
        },
        origins: {
          Default: 'Valor por defecto de la plataforma',
          Law: 'Ley vigente',
          Tenant: 'Organización',
          Employee: 'Excepción de este trabajador',
        },
        origin: '{{level}}: {{name}}',
        noValue: 'Sin valor',
        yes: 'Sí',
        no: 'No',
        defaultRule: 'Regla por defecto de la plataforma',
        unknownRule: 'Una regla que no puedes ver',
        ambiguous:
          'Empate: lo fijan dos equipos o dos grupos de la misma prioridad con valores distintos.',
        superseded: 'La ley de ese día queda por encima de un valor de la organización.',
        ambiguousSummary:
          'Una clave se decidió por un empate: revisa los equipos o grupos del trabajador.',
        ambiguousSummary_other:
          '{{count}} claves se decidieron por un empate: revisa los equipos o grupos del trabajador.',
        notFound: 'Ese trabajador ya no existe o está fuera de tu alcance.',
        noEmployment: 'El trabajador no tenía relación laboral o adscripción el {{date}}.',
      },
      // UX-096, partial: the members of a group (RF-ADM-012), who enter and leave it one by one.
      members: {
        group: 'Grupo de políticas',
        title: 'Miembros de {{name}}',
        intro:
          'Quién recibe los valores de este grupo y desde qué día, con las membresías que ya terminaron. Solo ves a los trabajadores de tu alcance.',
        add: 'Agregar trabajador',
        inactive: 'El grupo está inactivo: nadie nuevo entra a él.',
        added: 'Agregaste a {{name}} desde el {{date}}.',
        ended: '{{name}} sale del grupo después del {{date}}.',
        backToGroups: 'Volver a los grupos',
        list: {
          caption: 'Miembros de {{name}} con los días de cada membresía',
          name: 'Trabajador',
          from: 'Desde',
          lastDay: 'Último día',
          noEnd: 'Sin fin',
          status: 'Estado',
          end: 'Terminar',
          endMember: 'Terminar la membresía de {{name}}',
          more: 'Cargar más',
        },
        statuses: {
          Upcoming: 'Por empezar',
          Active: 'Vigente',
          Ended: 'Terminada',
        },
        empty: {
          title: 'Este grupo todavía no tiene miembros',
          body: 'Agrega a los trabajadores que deben recibir sus valores.',
        },
        form: {
          title: 'Agregar un trabajador a {{name}}',
          intro:
            'Busca al trabajador y elige el primer día en que recibe los valores del grupo. Puede estar en varios grupos a la vez.',
          employeeError: 'Elige un trabajador de la búsqueda.',
          validFrom: 'Primer día en el grupo',
          validFromHelp: 'Hoy, salvo que elijas otro día.',
          validFromError: 'Elige el primer día en el grupo.',
          dateConflict:
            'Ese día no es posible: el trabajador debe estar trabajando sin interrupción desde ese día y, si ya estuvo en el grupo, después de su último día en él.',
          submit: 'Agregar al grupo',
          cancel: 'Cancelar',
          refused: {
            forbidden: {
              title: 'Fuera de tu alcance',
              body: 'Ese trabajador no está en las áreas o centros que administras.',
            },
            notFound: {
              title: 'Ya no existe',
              body: 'El grupo o el trabajador ya no existe. Vuelve a la lista de miembros.',
            },
            member: {
              title: 'No se puede agregar',
              body: 'El trabajador ya está en este grupo, o está dado de baja. Revisa la lista de miembros.',
            },
            inactive: {
              title: 'Grupo inactivo',
              body: 'El grupo está inactivo: nadie nuevo entra a él.',
            },
          },
        },
        end: {
          title: 'Terminar una membresía',
          intro:
            'Elige el último día en que el trabajador recibe los valores del grupo. La membresía queda en el historial.',
          summary: '{{name}} está en {{group}} desde el {{from}}.',
          lastDay: 'Último día en el grupo',
          lastDayHelp:
            'Desde el día siguiente toma sus valores de sus otros grupos o de la organización.',
          lastDayError: 'Elige un día desde el {{from}}.',
          conflict: 'El último día es el {{from}} o después.',
          notMember: 'Este trabajador no tiene una membresía vigente en el grupo.',
          submit: 'Terminar membresía',
          cancel: 'Cancelar',
          refused: {
            forbidden: {
              title: 'Fuera de tu alcance',
              body: 'Ese trabajador no está en las áreas o centros que administras.',
            },
            notFound: {
              title: 'Ya no existe',
              body: 'El grupo o el trabajador ya no existe. Vuelve a la lista de miembros.',
            },
            ended: {
              title: 'Ya terminó',
              body: 'El trabajador ya no está en el grupo: alguien terminó su membresía. Vuelve a la lista de miembros.',
            },
          },
        },
      },
    },
    // UX-091, the employers (razones sociales) of the tenant (RF-ADM-002; BLK-F1-008 parts 8c-1 and 8c-2, their registrations with the IMSS).
    employers: {
      title: 'Razones sociales',
      intro:
        'Las razones sociales (patrones) de tu organización. Los registros, los reportes y las exportaciones se separan por razón social.',
      add: 'Nueva razón social',
      created: 'Se agregó la razón social {{name}}.',
      saved: 'Se guardaron los cambios de {{name}}.',
      deactivated: 'Se desactivó la razón social {{name}}. Conserva su historial.',
      empty: {
        title: 'Aún no hay razones sociales',
        body: 'Agrega la primera con su RFC y su domicilio fiscal.',
      },
      list: {
        caption: 'Razones sociales de la organización',
        legalName: 'Razón social',
        rfc: 'RFC',
        personType: 'Persona',
        jurisdiction: 'Jurisdicción',
        status: 'Estado',
        actions: 'Acciones',
        edit: 'Editar',
        editLabel: 'Editar {{name}}',
        deactivate: 'Desactivar',
        deactivateLabel: 'Desactivar {{name}}',
        registrations: 'Registros patronales',
        registrationsLabel: 'Registros patronales de {{name}}',
        more: 'Mostrar más',
      },
      personTypes: { Moral: 'Moral', Physical: 'Física' },
      jurisdictions: { Federal: 'Federal', Local: 'Local' },
      statuses: { Active: 'Activa', Inactive: 'Desactivada' },
      deactivate: {
        title: '¿Desactivar {{name}}?',
        body: 'Una razón social nunca se elimina: conserva sus trabajadores, sus registros y su historial, y ya no se le agregan centros ni registros patronales.',
        confirm: 'Desactivar',
        cancel: 'Cancelar',
        changed:
          'Alguien cambió esta razón social mientras la veías. Ya mostramos la versión actual; revísala y vuelve a intentarlo.',
        notFound: 'Esta razón social ya no existe.',
        forbidden: {
          title: 'No puedes desactivar razones sociales',
          body: 'Agregar, cambiar y desactivar razones sociales es del administrador de la organización.',
        },
      },
      form: {
        newTitle: 'Nueva razón social',
        editTitle: 'Editar {{name}}',
        intro: 'Los datos del patrón como aparecen en su constancia de situación fiscal.',
        legalName: 'Razón social',
        legalNameError: 'Escribe la razón social, de 1 a 254 caracteres.',
        personType: 'Tipo de persona',
        rfc: 'RFC',
        rfcHelpMoral:
          '12 caracteres: tres letras, la fecha de constitución (AAMMDD) y la homoclave.',
        rfcHelpPhysical:
          '13 caracteres: cuatro letras, la fecha de nacimiento (AAMMDD) y la homoclave.',
        rfcError: 'RFC con formato inválido.',
        rfcTaken: 'Ya existe una razón social con ese RFC en tu organización.',
        taxRegime: 'Régimen fiscal (opcional)',
        taxRegimeHelp: 'La clave de tres dígitos del catálogo del SAT; por ejemplo, 601.',
        taxRegimeError: 'El régimen fiscal es una clave de tres dígitos.',
        address: 'Domicilio fiscal',
        legalRepresentative: 'Representante legal (opcional)',
        legalRepresentativeHelp: 'Aparece en los documentos de la razón social.',
        legalRepresentativeError: 'El representante legal lleva hasta 200 caracteres.',
        jurisdiction: 'Jurisdicción laboral',
        jurisdictionHelp:
          'Federal para las ramas y empresas del artículo 527 de la Ley Federal del Trabajo; Local para las demás.',
        submit: 'Guardar',
        cancel: 'Cancelar',
        changed:
          'Alguien cambió esta razón social mientras la editabas. Vuelve a cargarla para ver la versión actual.',
        reload: 'Volver a cargar',
        notFound: 'Esta razón social ya no existe.',
        forbidden: {
          title: 'No puedes guardar razones sociales',
          body: 'Agregar, cambiar y desactivar razones sociales es del administrador de la organización.',
        },
      },
      registrations: {
        title: 'Registros patronales de {{name}}',
        intro:
          'Los registros patronales del IMSS de esta razón social. Un registro es de toda la razón social o de uno de los centros de trabajo donde opera.',
        back: 'Volver a razones sociales',
        add: 'Agregar registro patronal',
        added: 'Se agregó el registro patronal {{number}}.',
        deactivated: 'Se desactivó el registro patronal {{number}}. Conserva su historial.',
        inactiveEmployer:
          'Esta razón social está desactivada: ya no se le agregan registros patronales.',
        sitesError: {
          title: 'No se pudieron leer los centros de trabajo',
          body: 'Los registros se muestran sin el nombre de su centro. Intenta de nuevo.',
        },
        empty: {
          title: 'Aún no hay registros patronales',
          body: 'Los registros patronales del IMSS de esta razón social aparecen aquí cuando se agregan.',
        },
        list: {
          caption: 'Registros patronales de la razón social',
          number: 'Registro patronal',
          workSite: 'Centro de trabajo',
          wholeEmployer: 'Toda la razón social',
          unknownSite: 'Centro no disponible',
          loadingSite: 'Cargando el centro…',
          unreadSite: 'Centro sin leer',
          status: 'Estado',
          actions: 'Acciones',
          deactivate: 'Desactivar',
          deactivateLabel: 'Desactivar el registro patronal {{number}}',
          more: 'Mostrar más',
        },
        statuses: { Active: 'Activo', Inactive: 'Desactivado' },
        deactivate: {
          title: '¿Desactivar el registro patronal {{number}}?',
          body: 'Un registro patronal nunca se elimina: queda desactivado y conserva su historial.',
          confirm: 'Desactivar',
          cancel: 'Cancelar',
          notFound: 'Este registro patronal ya no existe.',
          forbidden: {
            title: 'No puedes desactivar registros patronales',
            body: 'Agregar y desactivar registros patronales es del administrador de la organización.',
          },
        },
        form: {
          title: 'Nuevo registro patronal de {{name}}',
          intro:
            'El registro patronal como aparece en la tarjeta de identificación patronal del IMSS.',
          number: 'Registro patronal',
          numberHelp: '11 caracteres: una letra o un dígito, y diez dígitos.',
          numberError:
            'El registro patronal lleva 11 caracteres: una letra o un dígito, y diez dígitos.',
          numberTaken: 'Ya existe un registro patronal con ese número en tu organización.',
          workSite: 'Centro de trabajo (opcional)',
          workSiteHelp:
            'Elige un centro solo si el registro es de ese centro. Aparecen los centros activos donde opera la razón social.',
          wholeEmployer: 'Toda la razón social',
          workSiteGone:
            'El centro que elegiste se desactivó: elige otro o deja toda la razón social.',
          submit: 'Guardar',
          cancel: 'Cancelar',
          inactive:
            'La razón social o el centro de trabajo están desactivados: ya no se les agregan registros patronales.',
          notFound: 'Esta razón social ya no existe.',
          forbidden: {
            title: 'No puedes agregar registros patronales',
            body: 'Agregar y desactivar registros patronales es del administrador de la organización.',
          },
        },
      },
    },
    // UX-092, the work sites of the tenant (RF-ADM-003; BLK-F1-008 part 8d): their data, zone and employers; the map comes with BLK-F1-010.
    sites: {
      title: 'Centros de trabajo',
      intro:
        'Los lugares donde trabaja tu gente, con su domicilio, su zona horaria y las razones sociales que operan en cada uno.',
      add: 'Nuevo centro de trabajo',
      created: 'Se agregó el centro de trabajo {{name}}.',
      saved: 'Se guardaron los cambios de {{name}}.',
      deactivated: 'Se desactivó el centro de trabajo {{name}}. Conserva su historial.',
      employersError: {
        title: 'No se pudieron leer las razones sociales',
        body: 'Los centros se muestran sin el nombre de sus razones sociales. Intenta de nuevo.',
      },
      empty: {
        title: 'Aún no hay centros de trabajo',
        body: 'Agrega el primero con su domicilio y las razones sociales que operan ahí.',
      },
      list: {
        caption: 'Centros de trabajo de la organización',
        name: 'Centro',
        code: 'Clave',
        kind: 'Tipo',
        timeZone: 'Zona horaria',
        employers: 'Razones sociales',
        unknownEmployer: 'Razón social no disponible',
        loadingEmployer: 'Cargando la razón social…',
        unreadEmployer: 'Razón social sin leer',
        status: 'Estado',
        actions: 'Acciones',
        edit: 'Editar',
        editLabel: 'Editar {{name}}',
        network: 'Agregar red de la oficina',
        networkLabel: 'Agregar red de la oficina a {{name}}',
        zones: 'Zonas',
        zonesLabel: 'Zonas para registrar de {{name}}',
        deactivate: 'Desactivar',
        deactivateLabel: 'Desactivar {{name}}',
        more: 'Mostrar más',
      },
      kinds: {
        Office: 'Oficina',
        Plant: 'Planta',
        Store: 'Tienda',
        Warehouse: 'CEDIS o almacén',
        Site: 'Obra',
        Other: 'Otro',
      },
      statuses: { Active: 'Activo', Inactive: 'Desactivado' },
      deactivate: {
        title: '¿Desactivar {{name}}?',
        body: 'Un centro de trabajo nunca se elimina: conserva sus razones sociales, sus registros y su historial, y ya no se le agrega ninguna razón social.',
        confirm: 'Desactivar',
        cancel: 'Cancelar',
        changed:
          'Alguien cambió este centro mientras lo veías. Ya mostramos la versión actual; revísala y vuelve a intentarlo.',
        notFound: 'Este centro de trabajo ya no existe.',
        forbidden: {
          title: 'No puedes desactivar centros de trabajo',
          body: 'Agregar, cambiar y desactivar centros de trabajo es de Recursos Humanos y del administrador de la organización.',
        },
      },
      form: {
        newTitle: 'Nuevo centro de trabajo',
        editTitle: 'Editar {{name}}',
        intro: 'El domicilio es el del centro, nunca el de una persona.',
        name: 'Nombre',
        nameError: 'Escribe el nombre, de 1 a 200 caracteres.',
        code: 'Clave',
        codeHelp: 'De 1 a 32 mayúsculas, dígitos, - o _; por ejemplo, MTY-01.',
        codeError:
          'La clave lleva de 1 a 32 mayúsculas, dígitos, - o _, y empieza con letra o dígito.',
        codeTaken: 'Ya existe un centro de trabajo con esa clave en tu organización.',
        kind: 'Tipo',
        address: 'Domicilio',
        timeZone: 'Zona horaria',
        timeZoneHelp:
          'Con ella se cuentan las jornadas y los días del centro. Si no eliges una, se usa la sugerida por el municipio o la entidad.',
        suggested: 'La sugerida por la entidad: {{zone}}',
        suggestedByMunicipality: 'La sugerida por el municipio: {{zone}}',
        suggestedPending: 'La sugerida por la entidad (elige la entidad)',
        suggestedByPoint: 'La sugerida por el municipio del punto (se busca al guardar)',
        location: 'Ubicación',
        locationIntro:
          'El punto del centro: abre el mapa de sus zonas y con él se busca su municipio. Pega sus coordenadas o elígelo en el mapa.',
        latitude: 'Latitud',
        longitude: 'Longitud',
        latitudeError: 'La latitud queda dentro de México (14 a 33) con hasta seis decimales.',
        longitudeError: 'La longitud queda dentro de México (-119 a -86) con hasta seis decimales.',
        locationPair: 'Escribe la latitud y la longitud, o ninguna.',
        pickOnMap: 'Elegir en el mapa',
        clearLocation: 'Quitar la ubicación',
        locationMap: 'Mapa para elegir el punto del centro: haz clic donde está.',
        mapFailed: 'No se pudo abrir el mapa',
        mapFailedBody:
          'Escribe la latitud y la longitud en sus campos. Lo que ya capturaste sigue en el formulario.',
        zone: '{{name}} ({{zone}})',
        employers: 'Razones sociales que operan aquí',
        employersHelp: 'Al menos una.',
        employersError: 'Elige al menos una razón social.',
        employersGone:
          'Se quitaron las razones sociales que se desactivaron: revisa las que operan aquí.',
        inactiveEmployer: '{{name}} (desactivada)',
        noEmployers: 'Primero agrega una razón social activa.',
        submit: 'Guardar',
        cancel: 'Cancelar',
        inactive:
          'Una de las razones sociales o el centro están desactivados: ninguna razón social empieza a operar ahí.',
        changed:
          'Alguien cambió este centro mientras lo editabas. Vuelve a cargarlo para ver la versión actual.',
        reload: 'Volver a cargar',
        notFound: 'Este centro de trabajo ya no existe.',
        forbidden: {
          title: 'No puedes guardar centros de trabajo',
          body: 'Agregar, cambiar y desactivar centros de trabajo es de Recursos Humanos y del administrador de la organización.',
        },
      },
    },
    // UX-092, "Zonas para registrar" (RF-ADM-004, BLK-F1-010 part 10g-1): the zones of a work site on its map, a new one, a change and the
    // deactivation, with an editor without a map (WCAG 2.5.7).
    zones: {
      title: 'Zonas para registrar de {{name}}',
      intro:
        'Las zonas donde cuenta un registro con ubicación en este centro: un círculo o un polígono cada una; por ejemplo, el edificio y el estacionamiento.',
      back: 'Volver a los centros de trabajo',
      add: 'Nueva zona',
      created: 'Se agregó la zona {{name}}.',
      saved:
        'Se guardaron los cambios de la zona {{name}}. Los registros anteriores conservan la zona con la que se evaluaron.',
      deactivated:
        'Se desactivó la zona {{name}}. Los registros anteriores conservan la zona con la que se evaluaron.',
      siteNotFound: 'Este centro de trabajo ya no existe.',
      siteInactive: 'Este centro está desactivado: conserva sus zonas, pero ya no se le agregan.',
      noLocation:
        'El centro no tiene ubicación, así que el mapa se abre en todo México mientras no haya una zona. Puedes agregarla al editar el centro.',
      map: 'Mapa de las zonas activas de {{name}}',
      showInactive: 'Mostrar también las zonas desactivadas',
      empty: {
        title: 'Aún no hay zonas en este centro',
        body: 'Dibuja la primera en el mapa o escribe sus coordenadas.',
      },
      list: {
        caption: 'Zonas del centro de trabajo',
        name: 'Zona',
        shape: 'Forma',
        since: 'Vigente desde',
        status: 'Estado',
        actions: 'Acciones',
        change: 'Cambiar',
        changeLabel: 'Cambiar la zona {{name}}',
        deactivate: 'Desactivar',
        deactivateLabel: 'Desactivar la zona {{name}}',
        history: 'Historial',
        historyLabel: 'Historial de la zona {{name}}',
        circle: 'Círculo de {{radius}} m',
        polygon: 'Polígono de {{count}} vértices',
        unknownShape: 'Forma que esta página no sabe mostrar',
        noVersion: 'Sin versión vigente',
        sinceAt: '{{date}} a las {{time}}',
      },
      statuses: { Active: 'Activa', Inactive: 'Desactivada' },
      simulate: {
        toggle: 'Simular registro aquí',
        title: 'Simular un registro',
        intro:
          'Haz clic en el mapa o escribe un punto para ver qué diría la zona de un registro hecho ahí ahora, con la precisión que indiques. No se guarda nada.',
        latitude: 'Latitud',
        longitude: 'Longitud',
        latitudeError: 'La latitud es un número de -90 a 90.',
        longitudeError: 'La longitud es un número de -180 a 180.',
        accuracy: 'Precisión en metros',
        accuracyHelp:
          'Qué tan lejos del punto podría estar el teléfono, según su propia lectura: al aire libre suele ser de 5 a 20 m.',
        accuracyError: 'La precisión es un número entero de 0 a 100,000 m.',
        submit: 'Simular',
        inside: 'Dentro de la zona {{name}}.',
        outside: 'Fuera, a {{distance}} m del borde de la zona {{name}}.',
        outsideNear: 'Fuera, a menos de 10 m del borde de la zona {{name}}.',
        noZone: 'Sin resultado de zona: el centro no tiene una zona vigente en este momento.',
        indeterminate:
          'Sin resultado de zona: la precisión de {{accuracy}} m pasa del máximo de {{max}} m y la lectura no cabe completa dentro de la zona {{name}}.',
        unknown: 'La respuesta fue «{{result}}», que esta página no sabe explicar.',
        thresholds:
          'Con una precisión máxima de {{max}} m y un margen de {{margin}} m, los del centro o, si no tiene, los de la organización.',
        forbidden: {
          title: 'No puedes simular registros',
          body: 'Simular un registro es de Recursos Humanos y del administrador de la organización.',
        },
      },
      history: {
        title: 'Historial de la zona {{name}}',
        intro:
          'Cada cambio de la zona es una versión nueva. Un registro conserva la versión con la que se evaluó, aunque la zona cambie o se desactive después.',
        back: 'Volver a las zonas de {{site}}',
        map: 'Mapa de la versión {{number}} de la zona {{name}}',
        caption: 'Versiones de la zona, la más reciente primero',
        number: 'Versión',
        shape: 'Forma',
        from: 'Desde',
        to: 'Hasta',
        current: 'Vigente',
        show: 'Ver en el mapa',
        showLabel: 'Ver la versión {{number}} en el mapa',
        notFound: 'Esta zona ya no existe en este centro.',
      },
      deactivate: {
        title: '¿Desactivar la zona {{name}}?',
        body: 'Una zona nunca se elimina: deja de contar desde ahora y los registros anteriores conservan la zona con la que se evaluaron. Si vuelve a hacer falta, se agrega como una zona nueva.',
        confirm: 'Desactivar',
        cancel: 'Cancelar',
        changed:
          'Alguien cambió esta zona mientras la veías. Ya mostramos la versión actual; revísala y vuelve a intentarlo.',
        notFound: 'Esta zona ya no existe.',
        forbidden: {
          title: 'No puedes desactivar zonas',
          body: 'Agregar, cambiar y desactivar zonas es de Recursos Humanos y del administrador de la organización, en los centros de su alcance.',
        },
      },
      reauth: {
        title: 'Confirma tu identidad',
        body: 'Guardar o desactivar una zona pide que hayas iniciado sesión hace poco. Confirma tu identidad y vuelve a esta página.',
        expired:
          'Tu confirmación de identidad venció antes de guardar, así que no se cambió nada. Confírmala de nuevo y vuelve a intentarlo.',
      },
      form: {
        newTitle: 'Nueva zona de {{site}}',
        changeTitle: 'Cambiar la zona {{name}}',
        intro:
          'Dibuja la zona en el mapa o escribe sus coordenadas. Un registro cuenta dentro si su ubicación cae en la zona, con el margen que da la política.',
        history:
          'Los registros anteriores conservan la zona con la que se evaluaron: un cambio de forma o de tamaño crea una versión nueva que cuenta desde que la guardas.',
        name: 'Nombre',
        nameHelp: 'Por ejemplo, Edificio o Estacionamiento.',
        nameError: 'Escribe el nombre, de 1 a 100 caracteres.',
        nameTaken: 'Otra zona activa de este centro ya tiene ese nombre.',
        mapTitle: 'En el mapa',
        manualTitle: 'Sin mapa, por coordenadas',
        manualIntro:
          'La misma zona, con el teclado: las coordenadas en grados decimales, con hasta seis decimales; por ejemplo, 25.686614 y -100.316113. Con «Ver en el mapa» el mapa la muestra.',
        shape: 'Forma',
        shapes: { Circle: 'Círculo', Polygon: 'Polígono' },
        shapeError: 'Dibuja la zona en el mapa, o elige su forma y escribe sus coordenadas.',
        latitude: 'Latitud del centro',
        longitude: 'Longitud del centro',
        latitudeError: 'Escribe la latitud en grados, de -90 a 90, con hasta seis decimales.',
        longitudeError: 'Escribe la longitud en grados, de -180 a 180, con hasta seis decimales.',
        radius: 'Radio en metros',
        radiusHelp: 'De 50 a 2,000 m.',
        radiusSlider: 'Radio en metros, con control deslizante',
        radiusError: 'El radio es un número entero de 50 a 2,000 m.',
        vertices: 'Vértices del polígono',
        verticesHelp: 'De 3 a 50, en orden alrededor de la zona.',
        verticesError: 'El polígono lleva de 3 a 50 vértices.',
        vertex: 'Vértice',
        latitudeColumn: 'Latitud',
        longitudeColumn: 'Longitud',
        vertexActions: 'Acciones',
        vertexLatitude: 'Latitud del vértice {{number}}',
        vertexLongitude: 'Longitud del vértice {{number}}',
        vertexError:
          'Escribe la latitud (de -90 a 90) y la longitud (de -180 a 180) del vértice {{number}}, con hasta seis decimales.',
        addVertex: 'Agregar vértice',
        removeVertex: 'Quitar el vértice {{number}}',
        show: 'Ver en el mapa',
        submit: 'Guardar',
        cancel: 'Cancelar',
        notFound: 'Esta zona ya no existe.',
        inactive:
          'Esta zona está desactivada: ya no se cambia. Si vuelve a hacer falta, agrégala como una zona nueva.',
        siteInactive: 'El centro de trabajo está desactivado: ya no se le agregan zonas.',
        changed:
          'Alguien cambió esta zona mientras la editabas. Vuelve a cargarla para ver la versión actual.',
        reload: 'Volver a cargar',
        forbidden: {
          title: 'No puedes guardar zonas',
          body: 'Agregar, cambiar y desactivar zonas es de Recursos Humanos y del administrador de la organización, en los centros de su alcance.',
        },
      },
    },
    // UX-094, the structure of the organization (RF-ADM-005 and RF-ADM-009, BLK-F1-008 parts 8e-1 to 8e-3): the tree of departments, the teams and
    // the direct managers.
    structure: {
      title: 'Estructura',
      intro:
        'Cómo se organiza tu gente: las áreas de la organización, cada una con las que cuelgan de ella, y los equipos.',
      tabs: {
        label: 'Secciones de Estructura',
        departments: 'Áreas',
        teams: 'Equipos',
        managers: 'Jefes',
        delegations: 'Delegaciones',
        routes: 'Rutas',
      },
      departments: {
        title: 'Áreas',
        tree: 'Áreas de la organización',
        add: 'Nueva área',
        created: 'Se agregó el área {{name}}.',
        saved: 'Se guardaron los cambios de {{name}}.',
        moved: 'Se movió el área {{name}} con todas las que cuelgan de ella.',
        deactivated: 'Se desactivó el área {{name}}. Conserva su historial.',
        empty: {
          title: 'Aún no hay áreas',
          body: 'Agrega la primera, por ejemplo Dirección general; las demás cuelgan de ella.',
        },
        code: 'Clave {{code}}',
        inactive: 'Desactivada',
        addChild: 'Agregar debajo',
        addChildLabel: 'Agregar debajo de {{name}}',
        edit: 'Editar',
        editLabel: 'Editar {{name}}',
        move: 'Mover',
        moveLabel: 'Mover {{name}}',
        deactivate: 'Desactivar',
        deactivateLabel: 'Desactivar {{name}}',
        path: '{{parent}} › {{name}}',
        root: 'Ninguna: queda como área principal',
        busy: 'Otro cambio del árbol de áreas está en curso. Intenta de nuevo en unos segundos.',
        forbidden: {
          title: 'Esta área está fuera de tu alcance',
          body: 'Puedes consultarla, pero solo cambias las áreas que te asignaron y las que cuelgan de ellas.',
        },
        moveForm: {
          title: 'Mover {{name}}',
          body: 'El área se lleva todas las que cuelgan de ella. El cambio aplica desde hoy.',
          parent: 'Nueva área de arriba',
          inactiveParent: 'El área de arriba que elegiste está desactivada: elige otra.',
          confirm: 'Mover',
          cancel: 'Cancelar',
          changed:
            'Alguien cambió esta área mientras la veías. Ya mostramos la versión actual; revísala y vuelve a intentarlo.',
          notFound: 'Esta área ya no existe.',
        },
        deactivateForm: {
          title: '¿Desactivar {{name}}?',
          body: 'Un área nunca se elimina: conserva su historial y ya no se le agregan áreas debajo.',
          hasChildren: 'Esta área tiene áreas activas debajo. Muévelas o desactívalas primero.',
          confirm: 'Desactivar',
          cancel: 'Cancelar',
          changed:
            'Alguien cambió esta área mientras la veías. Ya mostramos la versión actual; revísala y vuelve a intentarlo.',
          notFound: 'Esta área ya no existe.',
        },
        form: {
          newTitle: 'Nueva área',
          editTitle: 'Editar {{name}}',
          intro: 'Una clave corta identifica al área en los reportes y en las importaciones.',
          name: 'Nombre',
          nameError: 'Escribe el nombre del área, de hasta 200 caracteres.',
          code: 'Clave',
          codeHelp: 'Por ejemplo VENTAS o DIR-GRAL: mayúsculas, dígitos, - o _.',
          codeError:
            'La clave lleva de 1 a 32 mayúsculas, dígitos, - o _, y empieza con letra o dígito.',
          codeTaken: 'Ya existe un área con esa clave en tu organización.',
          parent: 'Área de arriba',
          parentHelp:
            'Déjala en "Ninguna" para un área principal. Caben hasta 10 niveles debajo de una principal.',
          inactiveParent: 'El área de arriba que elegiste está desactivada: elige otra.',
          submit: 'Guardar',
          cancel: 'Cancelar',
          changed:
            'Alguien cambió esta área mientras la editabas. Vuelve a cargarla para ver la versión actual.',
          reload: 'Volver a cargar',
          notFound: 'Esta área ya no existe.',
        },
      },
      // A team crosses the tree, the employers and the work sites (06 ENT-Team); its leader need not be one of its members (07 TeamDraft).
      teams: {
        title: 'Equipos',
        intro:
          'Grupos de trabajo que cruzan áreas, razones sociales y centros. Cada equipo puede tener una persona responsable, que no tiene que ser miembro.',
        add: 'Nuevo equipo',
        created: 'Se agregó el equipo {{name}}.',
        saved: 'Se guardaron los cambios de {{name}}.',
        empty: {
          title: 'Aún no hay equipos',
          body: 'Agrega el primero con su nombre y, si quieres, su responsable.',
        },
        list: {
          caption: 'Equipos de la organización',
          name: 'Equipo',
          leader: 'Responsable',
          noLeader: 'Sin responsable',
          leaderHidden: 'Asignado',
          leaderLoading: 'Cargando…',
          status: 'Estado',
          actions: 'Acciones',
          edit: 'Editar',
          editLabel: 'Editar {{name}}',
          members: 'Miembros',
          membersLabel: 'Miembros de {{name}}',
          more: 'Cargar más',
        },
        statuses: { Active: 'Activo', Inactive: 'Inactivo' },
        form: {
          newTitle: 'Nuevo equipo',
          editTitle: 'Editar {{name}}',
          intro:
            'El nombre del equipo y, si quieres, la persona responsable. Los miembros se agregan desde la lista de equipos.',
          name: 'Nombre',
          nameError: 'Escribe el nombre del equipo (hasta 200 caracteres).',
          leader: 'Responsable',
          leaderHelp:
            'La persona que responde por el equipo. No tiene que ser miembro. Busca a otra persona para cambiarla.',
          noLeader: 'Sin responsable',
          currentLeader: '{{name}}, responsable actual',
          currentLeaderHidden: 'La persona responsable actual',
          leaderNotFound: 'La persona elegida ya no existe: elige a otra.',
          leaderTerminated: 'La persona elegida está dada de baja: elige a alguien activo.',
          submit: 'Guardar',
          cancel: 'Cancelar',
          changed:
            'Alguien cambió este equipo mientras lo editabas. Vuelve a cargarlo para ver la versión actual.',
          reload: 'Volver a cargar',
          notFound: 'Este equipo ya no existe.',
          forbidden: {
            title: 'Fuera de tu alcance',
            body: 'Crear un equipo pide alcance sobre toda la organización, y cambiarlo pide alcance sobre el equipo. La persona responsable también debe estar en tu alcance.',
          },
        },
        // The members of a team with the days of each membership (D38): adding one or ending one never erases the history.
        members: {
          team: 'Equipo',
          title: 'Miembros de {{name}}',
          intro:
            'Quién está en este equipo y desde qué día, con las membresías que ya terminaron. Solo ves a los trabajadores de tu alcance.',
          add: 'Agregar trabajador',
          inactive: 'El equipo está inactivo: nadie nuevo entra a él.',
          added: 'Agregaste a {{name}} desde el {{date}}.',
          ended: '{{name}} sale del equipo después del {{date}}.',
          backToTeams: 'Volver a los equipos',
          list: {
            caption: 'Miembros de {{name}} con los días de cada membresía',
            name: 'Trabajador',
            from: 'Desde',
            lastDay: 'Último día',
            noEnd: 'Sin fin',
            status: 'Estado',
            end: 'Terminar',
            endMember: 'Terminar la membresía de {{name}}',
            more: 'Cargar más',
          },
          statuses: {
            Upcoming: 'Por empezar',
            Active: 'Vigente',
            Ended: 'Terminada',
          },
          empty: {
            title: 'Este equipo todavía no tiene miembros',
            body: 'Agrega a los trabajadores que forman parte de él.',
          },
          form: {
            title: 'Agregar un trabajador a {{name}}',
            intro:
              'Busca al trabajador y elige su primer día en el equipo. Puede estar en varios equipos a la vez.',
            employeeError: 'Elige un trabajador de la búsqueda.',
            validFrom: 'Primer día en el equipo',
            validFromHelp: 'Hoy, salvo que elijas otro día.',
            validFromError: 'Elige el primer día en el equipo.',
            dateConflict:
              'Ese día no es posible: el trabajador debe estar trabajando sin interrupción desde ese día y, si ya estuvo en el equipo, después de su último día en él.',
            submit: 'Agregar al equipo',
            cancel: 'Cancelar',
            refused: {
              forbidden: {
                title: 'Fuera de tu alcance',
                body: 'El equipo o el trabajador están fuera de tu alcance.',
              },
              notFound: {
                title: 'Ya no existe',
                body: 'El equipo o el trabajador ya no existe. Vuelve a la lista de miembros.',
              },
              member: {
                title: 'No se puede agregar',
                body: 'El trabajador ya está en este equipo, o está dado de baja. Revisa la lista de miembros.',
              },
              inactive: {
                title: 'Equipo inactivo',
                body: 'El equipo está inactivo: nadie nuevo entra a él.',
              },
            },
          },
          end: {
            title: 'Terminar una membresía',
            intro:
              'Elige el último día del trabajador en el equipo. La membresía queda en el historial.',
            summary: '{{name}} está en {{team}} desde el {{from}}.',
            lastDay: 'Último día en el equipo',
            lastDayHelp: 'Desde el día siguiente ya no forma parte del equipo.',
            lastDayError: 'Elige un día desde el {{from}}.',
            conflict: 'El último día es el {{from}} o después.',
            notMember: 'Este trabajador no tiene una membresía vigente en el equipo.',
            submit: 'Terminar membresía',
            cancel: 'Cancelar',
            refused: {
              forbidden: {
                title: 'Fuera de tu alcance',
                body: 'El equipo o el trabajador están fuera de tu alcance.',
              },
              notFound: {
                title: 'Ya no existe',
                body: 'El equipo o el trabajador ya no existe. Vuelve a la lista de miembros.',
              },
              ended: {
                title: 'Ya terminó',
                body: 'El trabajador ya no está en el equipo: alguien terminó su membresía. Vuelve a la lista de miembros.',
              },
            },
          },
        },
      },
      // The direct managers (RF-ADM-009, D38): one in force per worker, with history; the chain never closes a cycle (CA1).
      managers: {
        title: 'Jefes directos',
        intro:
          'Busca a un trabajador para ver quién es su jefe directo, desde cuándo y quiénes lo fueron antes, y para cambiarlo. Cada trabajador tiene un solo jefe directo a la vez; quien no tiene jefe envía sus solicitudes a RH.',
        worker: 'Jefes directos de {{name}}',
        current: 'Su jefe directo es {{name}} desde el {{date}}.',
        currentHidden: 'Tiene un jefe directo fuera de tu alcance desde el {{date}}.',
        none: 'No tiene jefe directo: sus solicitudes van a RH.',
        assigned: 'Desde el {{date}}, {{manager}} es jefe directo de {{name}}.',
        history: {
          caption: 'Jefes directos de {{name}} con los días de cada uno',
          manager: 'Jefe directo',
          from: 'Desde',
          lastDay: 'Último día',
          noEnd: 'Sin fin',
          status: 'Estado',
          hidden: 'Fuera de tu alcance',
        },
        statuses: {
          Upcoming: 'Por empezar',
          Active: 'Vigente',
          Ended: 'Terminada',
        },
        form: {
          title: 'Cambiar el jefe directo',
          intro:
            'Busca al nuevo jefe y elige desde qué día lo es. El jefe vigente deja de serlo el día anterior, y el historial no se reescribe.',
          search: 'Buscar al nuevo jefe',
          results: 'Personas encontradas',
          managerError: 'Elige al nuevo jefe de la búsqueda.',
          self: 'Nadie es su propio jefe directo: elige a otra persona.',
          same: 'Esa persona ya es su jefe directo.',
          cycle:
            'No se puede: {{worker}} ya es jefe de {{manager}}, directo o en la cadena de jefes.',
          validFrom: 'Primer día con el nuevo jefe',
          validFromHelp: 'Hoy o antes: un cambio para un día futuro se registra ese día.',
          validFromError: 'Elige el primer día con el nuevo jefe, hoy o antes.',
          dateConflict:
            'Ese día no es posible: el cambio va hoy o antes, después del primer día del jefe vigente, y en un día en que los dos trabajan sin interrupción.',
          submit: 'Cambiar jefe',
          busy: 'Otro cambio de jefes está en curso. Intenta de nuevo en unos segundos.',
          refused: {
            forbidden: {
              title: 'Fuera de tu alcance',
              body: 'El trabajador o el jefe están fuera de tu alcance.',
            },
            notFound: {
              title: 'Ya no existe',
              body: 'El trabajador o el jefe ya no existe. Búscalo de nuevo.',
            },
            changed: {
              title: 'No se puede cambiar',
              body: 'Alguien más pudo cambiar su jefe, o el trabajador o el jefe pudo darse de baja. Revisa el historial actualizado.',
            },
          },
        },
      },
      // The delegations of approvals (RN-202, RF-ADM-010; BLK-F2-004 part 4g): a manager, or HR for a manager of their scope, passes some kinds of
      // requests to another person for some days, both included.
      delegations: {
        title: 'Delegaciones',
        intro:
          'Quién aprueba por un jefe mientras está ausente: del primer al último día, ambos incluidos, y solo en los tipos de solicitud elegidos.',
        notApplied:
          'Por ahora las delegaciones quedan registradas, pero aún no cambian quién recibe las solicitudes ni pasan las pendientes.',
        ended: 'Se terminó la delegación de {{delegator}} en {{delegate}}.',
        add: 'Nueva delegación',
        created: 'Se registró la delegación de {{delegator}} en {{delegate}}.',
        createdBefore: 'La delegación ya se había registrado. La lista está actualizada.',
        resultLabel: 'Resultado del último cambio',
        showAll: 'Ver también las concluidas y las terminadas',
        unnamed: 'Sin nombre',
        empty: {
          open: 'No hay delegaciones activas ni programadas',
          all: 'Aún no hay delegaciones',
          body: 'Aquí aparecen las delegaciones de los jefes de tu alcance y las que das o recibes.',
        },
        list: {
          caption: 'Delegaciones de aprobación',
          delegator: 'Jefe que delega',
          delegate: 'Aprueba en su lugar',
          days: 'Días',
          range: 'Del {{from}} al {{to}}',
          kinds: 'Tipos de solicitud',
          pending: 'Pendientes',
          withPending: 'También las pendientes',
          onlyNew: 'Solo las nuevas',
          status: 'Estado',
          actions: 'Acciones',
          end: 'Terminar',
          endLabel: 'Terminar la delegación de {{delegator}} en {{delegate}}',
        },
        phases: {
          Scheduled: 'Programada',
          Current: 'Vigente',
          Past: 'Concluida',
          Ended: 'Terminada',
        },
        kinds: {
          LateArrivalPermission: 'Permiso para llegar tarde',
          EarlyDeparture: 'Salida anticipada',
          HourlyLeave: 'Permiso por horas',
          Vacation: 'Vacaciones',
          Leave: 'Permisos y licencias',
          MedicalLeave: 'Incapacidad',
          Overtime: 'Horas extra',
          PunchCorrection: 'Corrección de registro',
          OvertimeRatification: 'Ratificación de horas extra',
          Justification: 'Justificación de retardo o falta',
          WorkModeException: 'Trabajo desde otro lugar',
          BusinessTrip: 'Viaje o comisión',
        },
        session: {
          title: 'Tu sesión terminó',
          body: 'Vuelve a entrar para continuar.',
          action: 'Volver a entrar',
        },
        end: {
          title: '¿Terminar la delegación de {{delegator}} en {{delegate}}?',
          body: 'Deja de aplicar desde ahora y queda en la lista como terminada, con sus días. Si estaba programada, ya no empieza.',
          confirm: 'Terminar delegación',
          applied: 'La delegación ya se había terminado. La lista está actualizada.',
          retry: 'Intentar de nuevo',
          refused: {
            forbidden: 'No tienes permiso para terminar delegaciones.',
            notFound:
              'Esta delegación ya no existe o está fuera de tu alcance. La lista está actualizada.',
            ended: 'Esta delegación ya terminó o su último día ya pasó. La lista está actualizada.',
            changed:
              'Alguien cambió esta delegación mientras la veías. La lista está actualizada: revísala y vuelve a intentarlo.',
            running: 'La delegación se sigue terminando. Intenta de nuevo en unos segundos.',
            unknown:
              'No sabemos si se terminó porque se perdió la respuesta. Intenta de nuevo: no se terminará dos veces.',
            other: 'No se pudo terminar la delegación.',
          },
        },
        // The form of a new delegation (BLK-F2-004 part 4g-2): for HR and the administrator, who find people (PA-F2-004-32).
        form: {
          title: 'Nueva delegación',
          intro:
            'Elige de quién son las aprobaciones, quién decide en su lugar, los días y los tipos de solicitud.',
          whose: '¿De quién son las aprobaciones?',
          mine: 'Las mías',
          other: 'Las de un jefe de mi alcance',
          whoseError: 'Elige de quién son las aprobaciones.',
          delegatorSearch: 'Buscar al jefe',
          delegatorResults: 'Jefe que delega',
          delegatorError: 'Elige al jefe en la búsqueda.',
          delegateSearch: 'Buscar a quien aprueba en su lugar',
          delegateResults: 'Aprueba en su lugar',
          delegateError: 'Elige en la búsqueda a quien aprueba en su lugar.',
          self: 'Elige a otra persona: nadie aprueba en su propio lugar.',
          startDate: 'Primer día',
          startDateHelp: 'Hoy o después, en la zona del centro de trabajo del jefe.',
          startDateError: 'Elige el primer día.',
          endDate: 'Último día',
          endDateHelp: 'Ese día también se incluye.',
          endDateError: 'Elige el último día.',
          endBeforeStart: 'El último día es el primero o uno posterior.',
          kinds: 'Tipos de solicitud',
          kindsError: 'Elige al menos un tipo de solicitud.',
          pending: 'Pasarle también las pendientes',
          pendingHelp:
            'Las solicitudes de esos tipos que ya esperan al jefe también pasan a quien aprueba en su lugar.',
          submit: 'Registrar delegación',
          cancel: 'Cancelar',
          sending: 'Registrando la delegación…',
          resultLabel: 'Resultado de registrar la delegación',
          retry: 'Intentar de nuevo',
          refused: {
            forbidden: 'No tienes permiso para registrar delegaciones.',
            notFound:
              'El jefe o quien aprueba en su lugar ya no existe o está fuera de tu alcance. Búscalos de nuevo.',
            overlap:
              'El jefe ya delega uno de esos tipos en alguno de esos días. Termina esa delegación en la lista, o elige otros días o tipos.',
            inactive:
              'El jefe o quien aprueba en su lugar no tiene una relación laboral vigente. Elige a otra persona.',
            running: 'La delegación se sigue registrando. Intenta de nuevo en unos segundos.',
            unknown:
              'No sabemos si se registró porque se perdió la respuesta. Intenta de nuevo: no se registrará dos veces.',
            other: 'No se pudo registrar la delegación.',
          },
        },
      },
      // The routes of approval, read only, and "¿A quién llegaría?" (RF-ADM-009, RN-200, RN-203; BLK-F2-004 part 4k-1). The editor is part 4k-2.
      routes: {
        title: 'Rutas',
        intro:
          'Quién decide cada tipo de solicitud, nivel por nivel, y qué pasa si nadie decide a tiempo. Una ruta puede ser de toda la organización, de una razón social o de un grupo de políticas; aplica la más específica.',
        unknown: 'Sin dato',
        version: 'Versión {{version}}',
        validFrom: 'Vigente desde el {{from}}',
        validRange: 'Vigente del {{from}} al {{to}}',
        levels: 'Niveles',
        level: 'Nivel {{level}}: {{who}}',
        optional: 'Opcional: solo si {{threshold}}',
        correctionPolicy: 'Quien diga la política de correcciones',
        cutover: 'Después del corte:',
        assignees: {
          DirectManager: 'Jefe directo',
          ManagerOfManager: 'Jefe del jefe',
          HrOfScope: 'RH del alcance',
          SpecificUser: 'Usuario específico',
          PolicyReference: 'Según una política',
        },
        when: {
          days: 'son más de {{value}} días',
          minutes: 'son más de {{value}} minutos',
          other: '{{fact}} es mayor que {{value}}',
        },
        escalation: {
          title: 'Si nadie decide:',
          window: 'tras {{window}} ({{clock}}) avisa a {{destinations}}.',
          lead: 'En un permiso, también avisa {{lead}} antes del inicio pedido.',
          then: ' y luego a ',
          natural: 'horas naturales',
          business: 'horas laborables',
          noticeOnly: 'no escala; al abrirse avisa a {{notify}}.',
        },
        list: {
          title: 'Rutas configuradas',
          series: '{{kind}} · {{scope}}',
          versions: 'Versiones',
          empty: 'Aún no hay rutas',
          emptyBody:
            'Las rutas de toda la organización se crean solas al darla de alta. Si no aparecen, todavía se están preparando.',
          add: 'Nueva ruta',
          resultLabel: 'Resultado del último cambio',
          saved: 'Se guardó la ruta; ya está en la lista.',
          savedBefore: 'Ya existe una ruta equivalente; aquí está en la lista.',
          equivalent: 'La versión equivalente ya existe; aquí está en la lista.',
          equivalentLater:
            'La versión equivalente ya existe, y la ruta ya tiene versiones posteriores; aquí están en la lista.',
          unchanged: 'No hubo cambios; la versión ya existe.',
          nextVersion: 'Nueva versión',
          nextVersionOf: 'Nueva versión de {{series}}',
        },
        editor: {
          title: 'Nueva ruta',
          intro:
            'La primera versión de la ruta de un tipo de solicitud en un alcance que todavía no tiene una. Los niveles obligatorios del tipo no cambian; solo se agrega su nivel opcional, con su umbral.',
          scope: 'Alcance',
          chooseScope: 'Elige uno',
          validFrom: 'Vigente desde',
          validFromHelp:
            'Mañana o después, en la zona de la organización: la historia de una ruta no se reescribe.',
          mandatory: '(obligatorio)',
          noOptional: 'Este tipo no tiene nivel opcional.',
          noFact:
            'Su nivel opcional todavía no se puede activar: no tiene un umbral que se pueda medir.',
          optional: 'Agregar el nivel {{level}} opcional',
          assignee: 'Quién decide el nivel opcional',
          chooseAssignee: 'Elige quién',
          people: {
            label: 'Usuario configurado del nivel opcional',
            choose: 'Elige a la persona',
            help: 'Son las personas activas de la organización. Elegir a una la deja como usuario configurado del nivel; la lista no dice quién puede aprobar.',
            reading: 'Leyendo las personas activas de la organización…',
            failed:
              'No se pudo leer completa la lista de personas activas, así que no se muestra ninguna. Vuelve a leerla para elegir a una.',
            unavailable:
              'La lista de personas activas no está disponible aquí: tiene más personas de las que este editor muestra o no se pudo leer en orden, así que no se muestra ninguna. Puedes elegir otra opción para el nivel, como RH del alcance.',
            retry: 'Leer otra vez las personas',
            marker: {
              gone: 'Usuario configurado que ya no está entre las personas activas',
              keptHomonym: 'Usuario configurado de esta versión (su nombre se repite)',
              chosenHomonym: 'Persona elegida cuyo nombre ahora se repite',
            },
            markerHelp: {
              gone: 'Para guardar, elige a otra persona o cambia quién decide el nivel opcional.',
              keptHomonym:
                'Se conserva tal como está en la versión; para cambiarlo, elige a una persona cuyo nombre no se repita.',
              chosenHomonym: 'Elige a una persona cuyo nombre no se repita.',
            },
            homonym: '{{name}} (más de una persona con este nombre)',
            homonymsHelp:
              'Hay personas con el mismo nombre: aquí no se distinguen, así que no se pueden elegir. Puedes elegir otra opción para el nivel, como RH del alcance.',
            withoutPermission:
              'Un usuario específico solo se puede elegir con el permiso para administrar los roles de las personas.',
          },
          threshold: {
            days: 'Solo si son más de estos días',
            minutes: 'Solo si son más de estos minutos',
          },
          thresholdHelp: 'Un número entero; el nivel aplica cuando la solicitud lo supera.',
          window: 'Plazo para decidir',
          windowHelp: 'En horas y minutos, por ejemplo 48:00 o 1:30.',
          clock: 'Cómo se cuenta el plazo',
          chooseClock: 'Elige cómo',
          destinations: 'A quién avisa, en orden (hasta {{max}})',
          first: 'Primero',
          second: 'Después',
          chooseDestination: 'Elige a quién',
          none: 'Nadie más',
          lead: 'Anticipación al inicio pedido, en minutos',
          leadHelp:
            'Opcional. Avisa esos minutos antes del inicio del permiso si nadie ha decidido.',
          submit: 'Guardar la ruta',
          cancel: 'Cancelar',
          sending: 'Guardando la ruta…',
          resultLabel: 'Resultado de guardar la ruta',
          retry: 'Intentar de nuevo',
          check: 'Revisar si se guardó',
          checking: 'Revisando la ruta…',
          issues: {
            kindMissing: 'Elige el tipo de solicitud.',
            scopeMissing: 'Elige el alcance.',
            scopeIdMissing: 'Elige la razón social o el grupo de políticas.',
            validFromMissing: 'Escribe el primer día.',
            assigneeMissing: 'Elige quién decide el nivel opcional.',
            userMissing: 'Elige a la persona del nivel opcional.',
            peopleUnavailable: 'Lee completa la lista de personas activas para elegir a una.',
            userGone:
              'La persona elegida ya no aparece entre las personas activas de la organización. Elige a otra.',
            userAmbiguous:
              'Hay más de una persona con ese nombre y aquí no se distinguen. Elige a una persona cuyo nombre no se repita, u otra opción para el nivel.',
            thresholdInvalid: 'El umbral es un número entero de 0 a 2147483647.',
            windowInvalid:
              'Escribe el plazo en horas y minutos, por ejemplo 48:00 (hasta 999999:59).',
            windowZero: 'El plazo es de más de 0 minutos.',
            clockMissing: 'Elige cómo se cuenta el plazo.',
            destinationMissing: 'Elige a quién avisa primero.',
            destinationRepeated:
              'Avisa a lo más a dos destinos, sin repetir: el jefe del jefe y RH del alcance.',
            leadInvalid: 'La anticipación es un número entero de minutos, de 0 a 999999.',
          },
          refused: {
            forbidden: 'No tienes permiso para crear rutas.',
            notFound:
              'La razón social, el grupo de políticas o el usuario específico ya no está activo en la organización. Revisa tu elección.',
            exists:
              'Este tipo de solicitud ya tiene una ruta en ese alcance. Un cambio es una versión nueva de esa ruta.',
            notProvisioned:
              'Las rutas de la organización todavía se están preparando. Vuelve a intentarlo más tarde.',
            running:
              'La ruta todavía se está guardando. Intenta de nuevo con lo mismo en unos segundos, o revisa si se guardó; mientras tanto no se puede cambiar.',
            unknown:
              'No sabemos si la ruta se guardó: no llegó la respuesta. Intenta de nuevo con lo mismo (no se guardará dos veces) o revisa si se guardó; mientras tanto no se puede cambiar.',
            notYet:
              'Todavía no aparece una ruta de ese tipo en ese alcance, pero el envío anterior aún puede guardarse. Intenta de nuevo con lo mismo para saber qué pasó.',
            checkFailed:
              'No se pudo revisar si la ruta se guardó. Intenta de nuevo con lo mismo o revisa otra vez.',
            different:
              'Ya hay una ruta de ese tipo en ese alcance, distinta de la que mandaste. Revísala en la lista: un cambio es una versión nueva de ella.',
            other: 'No se pudo guardar la ruta.',
          },
        },
        nextVersion: {
          title: 'Nueva versión',
          intro:
            'Reemplaza a la versión {{version}} ({{validity}}) desde el día que elijas; el tipo y el alcance no cambian. Empieza con sus niveles y su escalamiento.',
          missing: 'Esta ruta ya no está en la lista. Vuelve a la lista y elige una.',
          blocked: {
            notEditable:
              'Esta versión tiene algo que este editor todavía no cambia. Su versión siguiente aún no se puede crear desde aquí.',
            noPeople:
              'Esta versión tiene un nivel de un usuario específico. Verlo y elegirlo pide el permiso para administrar los roles de las personas, así que su versión siguiente no se puede crear desde aquí.',
            reading:
              'Leyendo las personas activas para mostrar el usuario específico de esta versión…',
            peopleFailed:
              'No se pudo leer completa la lista de personas activas. Esta versión tiene un usuario específico, así que no se muestra hasta leerla completa, para no cambiarlo sin que lo veas.',
            peopleUnavailable:
              'La lista de personas activas no está disponible aquí: tiene más personas de las que este editor muestra o no se pudo leer en orden. Esta versión tiene un usuario específico, así que no se muestra, para no cambiarlo sin que lo veas.',
          },
          validFromHelp:
            'Mañana o después en la zona de la organización, y después del primer día de la versión que reemplazas. Lo revisa el servidor.',
          submit: 'Guardar la versión',
          sending: 'Guardando la versión…',
          checking: 'Revisando la ruta…',
          resultLabel: 'Resultado de guardar la versión',
          earlierUncertain:
            'Además, todavía no sabemos si tu envío anterior se guardó. Recarga para revisar la ruta antes de mandar otra.',
          earlierFound:
            'Ya existe una versión equivalente a tu envío anterior; aquí está la ruta como está ahora.',
          earlierGone:
            'Tu envío anterior no se guardó: la ruta ya tiene otra versión después de la que reemplazaba. Aquí está la ruta como está ahora.',
          earlierStillUncertain:
            'Todavía no sabemos si tu envío anterior se guardó: aún no aparece en la ruta. Recarga otra vez antes de mandar otra para saberlo.',
          checkAgain: 'Revisar otra vez',
          reload: 'Recargar',
          refused: {
            forbidden: 'No tienes permiso para cambiar rutas.',
            notFound:
              'La ruta o el usuario específico de un nivel ya no existe en la organización; no se guardó nada. Vuelve a la lista con «Cancelar».',
            stale:
              'La ruta cambió desde que la abriste. Recarga para ver la versión de ahora; no se guardó nada.',
            reloadFailed:
              'No se pudo leer completa la ruta, así que el formulario sigue con la versión que tenía y nada de antes se da por resuelto. Vuelve a recargar.',
            replaced:
              'Esta versión ya tiene una posterior. Recarga para crear la nueva sobre la última; no se guardó nada.',
            dateConflict:
              'La nueva versión debe empezar después del primer día de la que reemplaza. Elige otro día. Si otra versión de esta ruta se guardó al mismo tiempo, recarga para revisarla antes de mandar otra.',
            fields: 'No se guardó: revisa los campos marcados.',
            earlierSaved:
              'Ya existe una versión equivalente a tu envío anterior; esta, distinta, no se guardó. Recarga para revisar la ruta antes de mandar otra.',
            notYet:
              'No sabemos si la versión se guardó: no llegó la respuesta y todavía no aparece; el envío puede seguir en camino. No se volverá a mandar. Revisa otra vez, o recarga para revisar la ruta antes de mandar otra.',
            checkFailed:
              'No sabemos si la versión se guardó: no se pudo leer completa la ruta. No se volverá a mandar. Revisa otra vez, o recarga.',
            different:
              'La ruta ya tiene otra versión después de la que reemplazabas, distinta de la que mandaste. Recarga para revisarla antes de mandar otra.',
            other: 'No se pudo guardar la versión.',
          },
        },
        preview: {
          title: '¿A quién llegaría?',
          intro:
            'Elige a una persona y un tipo de solicitud para ver quién decidiría cada nivel si la pidiera hoy. Es una vista aproximada: no crea ninguna solicitud.',
          search: 'Buscar a la persona',
          results: 'Persona',
          personError: 'Elige a la persona en la búsqueda.',
          kind: 'Tipo de solicitud',
          chooseKind: 'Elige un tipo',
          kindError: 'Elige el tipo de solicitud.',
          submit: 'Ver a quién llegaría',
          result: '{{kind}} de {{name}}',
          potential:
            'Con la ruta vigente el {{date}} (zona {{zone}}). Es una vista aproximada, no una predicción exacta.',
          assumptions: 'Lo que supone esta vista:',
          noRoute: 'No hay una ruta vigente hoy para este tipo de solicitud y esta persona.',
          route: 'Ruta: versión {{version}} de {{scope}}',
          reaches: 'Llegaría a: {{who}}',
          person: '{{name}} ({{kind}})',
          fellBack:
            'No se resuelve como está configurado ({{configured}}): llegaría a quien sigue. La vista no dice el motivo.',
          levelOnly: 'Nivel {{level}}',
          fellBackReduced:
            'No se resuelve como está configurado: llegaría a quien sigue. La vista no dice el motivo.',
          inbox:
            'Esta vista no muestra plazos ni escalamientos: los pasos y plazos reales de una solicitud se ven en la bandeja de aprobaciones.',
          assumed:
            'Condicional: solo si {{threshold}}. Se muestra como si se cumpliera, porque sin una solicitud no se conocen sus días ni sus minutos.',
          refused: {
            forbidden: 'No tienes permiso para ver a quién llegaría una solicitud.',
            notFound: 'Esta persona ya no existe o está fuera de tu alcance. Búscala de nuevo.',
            invalid: 'No se pudo consultar ese tipo de solicitud.',
          },
        },
      },
    },
    // UX-092, the section "Red de la oficina" (RF-VER-009, BLK-F1-007 part 7b-2): the networks from which a web punch counts as made at the office.
    network: {
      title: 'Red de la oficina',
      intro:
        'Un marcaje web que llega desde una de estas redes cuenta como hecho en la oficina. Desde otra red se registra igual y queda «En revisión»: nunca se descarta. Una red de toda la organización vale para todos; la de un centro, para quienes trabajan ahí ese día.',
      add: 'Agregar red',
      added: 'Agregaste la red {{cidr}}.',
      deactivated:
        'Desactivaste la red {{cidr}}. Los marcajes que ya coincidieron con ella la conservan.',
      showInactive: 'Mostrar también las redes desactivadas',
      wholeTenant: 'Toda la organización',
      list: {
        caption: 'Redes desde las que cuenta un marcaje web',
        cidr: 'Red',
        label: 'Descripción',
        scope: 'Dónde cuenta',
        from: 'Desde',
        to: 'Último día',
        noEnd: 'Sin fin',
        status: 'Estado',
        actions: 'Acciones',
        deactivate: 'Desactivar',
        deactivateLabel: 'Desactivar la red {{cidr}} ({{label}})',
        unknownSite: 'Centro sin nombre visible',
        more: 'Cargar más',
      },
      statuses: {
        Active: 'Activa',
        Inactive: 'Desactivada',
      },
      empty: {
        title: 'Todavía no hay redes',
        body: 'Sin redes, un marcaje web que pide «Red permitida (IP)» queda «En revisión».',
      },
      // 05 §8.3, 07 §2.2: adding or deactivating a network asks for a recent authentication; the sign-in comes back here.
      reauth: {
        title: 'Confirma tu identidad',
        body: 'Agregar o desactivar una red pide que hayas iniciado sesión hace poco. Confirma tu identidad y vuelve a esta página.',
        expired:
          'Tu confirmación de identidad venció antes de guardar, así que no se cambió nada. Confírmala de nuevo y vuelve a intentarlo.',
        action: 'Confirmar mi identidad',
      },
      deactivate: {
        title: 'Desactivar la red {{cidr}}',
        body: 'Desde ese momento ningún marcaje coincide con «{{label}}». Los marcajes que ya coincidieron la conservan, y la red no se borra.',
        confirm: 'Desactivar red',
        cancel: 'Cancelar',
        changed:
          'Alguien cambió esta red mientras la veías, así que no se desactivó. La lista ya muestra la versión actual.',
        notFound: 'Esa red ya no existe. La lista ya se volvió a leer.',
        forbidden: {
          title: 'No puedes desactivar redes',
          body: 'Agregar y desactivar redes es del administrador de la organización.',
        },
      },
      // "Probar mi IP actual" (BLK-F1-007 part 7c-2): the address is shown only to the person it is of, when they ask.
      probe: {
        title: 'Probar mi IP actual',
        intro:
          'Desde la red de la oficina, revisa si ya está en la lista antes de que el equipo marque: el servidor dice desde qué dirección te ve, la misma que tendría un marcaje web hecho desde aquí.',
        action: 'Probar mi IP actual',
        address: 'El servidor ve tu conexión desde',
        matches:
          'Está en estas redes activas. Un marcaje web desde aquí nombraría la primera que sea de su centro o de toda la organización, si ese día cuenta:',
        since: 'desde el {{from}}',
        between: 'del {{from}} al {{to}}',
        none: 'No está en ninguna red activa: un marcaje web que pide «Red permitida (IP)» desde aquí quedaría «En revisión».',
        unknown:
          'El servidor no pudo saber desde qué dirección te conectas, así que un marcaje web que pide «Red permitida (IP)» desde aquí quedaría «En revisión».',
      },
      form: {
        title: 'Agregar una red',
        intro:
          'Escribe la red en notación CIDR, como la da tu proveedor de Internet. Una red no se edita: para cambiarla, agrega la nueva y desactiva la anterior.',
        cidr: 'Red (CIDR)',
        cidrHelp:
          'Por ejemplo, 201.150.10.0/24 o 2001:db8:10::/48. De /8 en IPv4 y de /16 en IPv6 en adelante.',
        cidrError: 'Escribe la red con su prefijo, por ejemplo 201.150.10.0/24.',
        cidrTaken:
          'Esa red ya está activa en el mismo lugar en días que se cruzan con estos. Desactiva la anterior o elige otros días.',
        label: 'Descripción',
        labelHelp: 'Para reconocerla, por ejemplo «Oficina piso 3».',
        labelError: 'Escribe una descripción de 1 a 100 caracteres.',
        scope: 'Dónde cuenta',
        scopes: {
          Tenant: 'En toda la organización',
          WorkSite: 'En un centro de trabajo',
        },
        workSite: 'Centro de trabajo',
        workSitePlaceholder: 'Elige un centro',
        workSiteError: 'Elige el centro de trabajo.',
        workSiteInactive: 'Ese centro está inactivo: no se le agregan redes.',
        workSiteNotFound: 'Ese centro ya no existe. Elige otro.',
        validFrom: 'Primer día',
        validFromError: 'Elige el primer día en que cuenta la red.',
        lastDay: 'Último día (opcional)',
        lastDayHelp: 'Déjalo vacío si la red no tiene fin.',
        lastDayError: 'El último día no puede ser antes del primero.',
        submit: 'Agregar red',
        cancel: 'Cancelar',
        forbidden: {
          title: 'No puedes agregar redes',
          body: 'Agregar y desactivar redes es del administrador de la organización.',
        },
      },
    },
    // UX-077, the workers (RF-ADM-006, BLK-F1-008 part 8f-1): the list with its filters and the registration of a new worker.
    people: {
      title: 'Personas',
      intro:
        'Los trabajadores de tu alcance, por apellido. Busca por el inicio de un nombre o apellido, o por el número de empleado completo.',
      add: 'Nuevo trabajador',
      importLink: 'Importar',
      imports: {
        title: 'Importar trabajadores',
        intro:
          'Da de alta a muchos trabajadores con un archivo CSV en lugar de capturarlos uno por uno. Primero revisamos el archivo y te mostramos qué filas tienen errores; nada se guarda hasta que tú lo confirmes.',
        back: 'Volver a Personas',
        status: 'Estado de la importación',
        template: {
          title: '1. Prepara el archivo',
          body: 'Usa la plantilla: una fila por trabajador, con el encabezado tal como viene. Las columnas obligatorias deben llevar valor; las demás pueden ir vacías. Los centros, las áreas y los jefes se escriben con su clave o su número de empleado.',
          download: 'Descargar plantilla CSV',
          describe: 'Ver descripción de columnas',
          caption: 'Columnas de la plantilla de trabajadores',
          column: 'Columna',
          required: 'Obligatoria',
          meaning: 'Qué lleva',
          yes: 'Sí',
          no: 'No',
          fileName: 'plantilla-trabajadores.csv',
        },
        columns: {
          numero_empleado:
            'El número del trabajador en su razón social: de 1 a 32 letras, dígitos, -, _, . o /. Es la clave de altas y actualizaciones.',
          rfc_razon_social:
            'El RFC de la razón social del trabajador, como está dado de alta en la organización.',
          nombre: 'El nombre o los nombres.',
          primer_apellido: 'El primer apellido.',
          segundo_apellido: 'El segundo apellido, si tiene.',
          nombre_corto:
            'El nombre de las listas y del kiosco; si va vacío, el nombre y el primer apellido.',
          correo: 'El correo para la invitación.',
          celular: 'El celular: 10 dígitos en México, o con + y la clave del país.',
          curp: 'La CURP (18 caracteres). Se guarda cifrada.',
          rfc: 'El RFC del trabajador como persona física (13 caracteres). Se guarda cifrado.',
          nss: 'El número de seguridad social (11 dígitos). Se guarda cifrado.',
          fecha_nacimiento:
            'Solo para quien aún no cumple 18: sirve para calcular el día en que cumple 16 y 18. La fecha de nacimiento nunca se guarda.',
          sin_horas_extra: 'Sí si el trabajador no puede hacer horas extra (sin la causa).',
          fecha_ingreso: 'El primer día de la relación laboral: aaaa-mm-dd o dd/mm/aaaa.',
          fecha_antiguedad: 'El día desde el que cuenta la antigüedad, si es antes del ingreso.',
          periodicidad_pago: 'Semanal, catorcenal, quincenal o mensual.',
          puesto_de_confianza: 'Sí si es personal de confianza (también registra su jornada).',
          centro: 'La clave del centro de trabajo de adscripción.',
          area: 'La clave del área, si tiene.',
          puesto: 'El puesto, si tiene.',
          jefe_numero_empleado:
            'El número de empleado de su jefe directo en la misma razón social, si tiene.',
        },
        upload: {
          title: '2. Sube el archivo',
          help: 'Un archivo .csv de hasta 20 MB, separado por comas, punto y coma o tabuladores.',
          drop: 'Arrastra aquí el archivo CSV',
          dropping: 'Suelta el archivo aquí',
          choose: 'Elegir archivo',
          fileLabel: 'Archivo CSV de trabajadores',
          none: 'Ningún archivo elegido',
          chosen: 'Archivo elegido: {{name}}',
          submit: 'Subir y revisar',
          notCsv: 'Elige un archivo con extensión .csv.',
          empty: 'El archivo está vacío.',
          tooLarge: 'El archivo pasa de 20 MB. Divídelo en partes más pequeñas.',
          oneFile: 'Elige un solo archivo.',
          invalid:
            'No pudimos leer el archivo. Revisa que sea un CSV con el encabezado de la plantilla y vuelve a intentarlo.',
          alreadyExists:
            'Este mismo archivo ya se subió y su importación sigue abierta o ya se aplicó. Si lo corregiste, súbelo de nuevo con los cambios.',
          openExisting: 'Ver esa importación',
          busy: 'Espera a que termine la subida de este archivo antes de elegir otro.',
          frozen:
            'No sabemos si el archivo anterior llegó. Reintenta con el mismo archivo o elige otro con "Elegir otro archivo".',
          unknown:
            'No sabemos si el archivo llegó: la respuesta se perdió o el servidor falló. Reintenta con el mismo archivo; si ya había llegado, no se sube dos veces.',
          running:
            'La subida de este archivo todavía se está procesando. Reintenta en unos segundos con el mismo archivo.',
          applied:
            'La subida de este archivo ya se había procesado, pero no recibimos su respuesta. Vuelve a elegir el archivo: si ya existe, te diremos cómo verla.',
          retry: 'Reintentar con el mismo archivo',
          chooseAnother: 'Elegir otro archivo',
          chooseAnotherHelp:
            'La subida anterior pudo haber llegado al servidor y su importación puede existir aunque no la veas aquí. Si eliges otro archivo, no se borra ni se cancela.',
          rateLimited:
            'Se subieron muchos archivos en poco tiempo. Espera unos minutos y vuelve a intentarlo.',
        },
        unavailable: {
          title: 'La importación no está disponible por ahora',
          body: 'Mientras esté apagada, ningún archivo se procesa. Puedes dar de alta a cada trabajador desde "Nuevo trabajador".',
        },
        progress: {
          Uploaded: 'Recibimos el archivo. En un momento empezamos a revisarlo.',
          Validating: 'Revisando el archivo…',
          Committing: 'Dando de alta a los trabajadores…',
        },
        review: {
          title: '3. Revisa el resultado',
          rows_one: '{{count}} fila',
          rows: '{{count}} filas',
          valid_one: '{{count}} válida',
          valid: '{{count}} válidas',
          errors: '{{count}} con errores',
          noValid:
            'Ninguna fila es válida. Corrige el archivo con la tabla de errores y vuelve a subirlo.',
          validOnly: 'Importar solo las válidas',
          allOrNothing: 'Importar todo o nada',
          reupload: 'Corregir y volver a subir',
          confirmValidOnly: '¿Dar de alta a las {{count}} filas válidas?',
          confirmAllOrNothing: '¿Dar de alta a las {{count}} filas?',
          confirmBody:
            'Se dan de alta los trabajadores de las filas válidas; las filas con errores no se importan.',
          confirmAllBody:
            'Se dan de alta todas las filas o ninguna: si una deja de ser válida al aplicarse, no se importa nada.',
          confirm: 'Importar',
          expiresNote: 'Tienes 24 horas desde la subida para confirmar la importación.',
        },
        errorsTable: {
          caption: 'Filas con errores',
          row: 'Fila',
          column: 'Columna',
          reason: 'Motivo',
          wholeRow: 'Toda la fila',
          more: 'Ver más errores',
          loadError: 'No se pudieron leer los errores del archivo.',
          fileProblem: 'Problema del archivo',
        },
        result: {
          title: '4. Resultado',
          committed_one: 'Listo: se dio de alta {{count}} trabajador.',
          committed: 'Listo: se dieron de alta {{count}} trabajadores.',
          halted:
            'La importación se detuvo antes de terminar y necesita la atención de RH o del equipo de operación.',
          failed:
            'La importación no se pudo completar y no se dio de alta a nadie. Revisa el archivo y vuelve a subirlo.',
          expired:
            'Pasaron 24 horas desde la subida sin confirmarla, así que la importación venció. Vuelve a subir el archivo.',
          code: 'Código: {{code}}',
          appliedSoFar_one: 'Hasta ahora se aplicó {{count}} fila.',
          appliedSoFar: 'Hasta ahora se aplicaron {{count}} filas.',
          newImport: 'Importar otro archivo',
          people: 'Ir a Personas',
        },
        commitError: {
          conflict:
            'La importación ya no se puede confirmar: cambió de estado o pasaron 24 horas desde la subida.',
          generic: 'No se pudo confirmar la importación. Intenta de nuevo.',
          running: 'La importación se está procesando. Volvemos a leer su estado en unos segundos.',
          unknown:
            'No sabemos si la confirmación llegó. Reintenta con el mismo modo: no se aplicará dos veces.',
          applied:
            'La confirmación ya se había pedido, pero no recibimos su respuesta. Te mostramos el estado actual de la importación.',
          retry: 'Reintentar la confirmación',
        },
        notFound: 'No encontramos esa importación.',
      },
      created: 'Registraste a {{name}}.',
      namesError: {
        title: 'No se pudieron leer los centros o las áreas',
        body: 'Los trabajadores se muestran sin el nombre de su centro o de su área. Intenta de nuevo.',
      },
      createdKiosk:
        'Registraste a {{name}}. Sin correo ni celular, solo marcará en un kiosco con la credencial o el PIN que le entregue RH.',
      filters: {
        label: 'Filtrar trabajadores',
        search: 'Buscar',
        searchHelp:
          'El inicio de un nombre o apellido, o el número de empleado completo. La CURP, el RFC y el NSS no se buscan aquí.',
        status: 'Situación',
        statuses: {
          Active: 'Vigentes',
          Terminated: 'De baja',
          all: 'Todos',
        },
        workSite: 'Centro de trabajo',
        allSites: 'Todos los centros',
      },
      list: {
        caption: 'Trabajadores de tu alcance',
        number: 'Número',
        name: 'Nombre',
        workSite: 'Centro',
        department: 'Área',
        position: 'Puesto',
        channel: 'Cómo marca',
        status: 'Situación',
        none: 'Sin dato',
        unknownSite: 'Centro no disponible',
        unknownDepartment: 'Área no disponible',
        loadingName: 'Cargando…',
        unreadName: 'Sin leer',
        more: 'Cargar más',
      },
      channels: {
        app: 'App y kiosco',
        kiosk: 'Solo kiosco',
      },
      statuses: {
        Active: 'Vigente',
        Terminated: 'Baja',
      },
      // UX-077 "cuenta" (BLK-F1-009 part 9i-2): where the account of each worker stands.
      accounts: {
        column: 'Cuenta',
        terminated: 'Baja',
        kioskOnly: 'Sin cuenta (kiosco)',
        notInvited: 'Sin invitar',
        active: 'Activa',
        invited: 'Invitación enviada',
        late: 'Sin activar, {{count}} día',
        late_other: 'Sin activar, {{count}} días',
        expired: 'Invitación vencida',
        revoked: 'Invitación cancelada',
      },
      empty: {
        title: 'No hay trabajadores vigentes',
        body: 'Registra uno con «Nuevo trabajador». Quienes están de baja aparecen al elegir «De baja» o «Todos».',
      },
      noMatch: {
        title: 'Nadie coincide',
        body: 'Prueba con otro nombre, otro número u otros filtros.',
      },
      form: {
        title: 'Nuevo trabajador',
        intro:
          'Los datos mínimos para llevar su asistencia: quién es, cómo se le contacta, para qué razón social trabaja y dónde.',
        person: 'Datos personales',
        givenNames: 'Nombre o nombres',
        givenNamesError: 'Escribe el nombre (hasta 100 caracteres).',
        familyName: 'Primer apellido',
        familyNameError: 'Escribe el primer apellido (hasta 100 caracteres).',
        secondFamilyName: 'Segundo apellido (opcional)',
        secondFamilyNameError: 'El segundo apellido lleva hasta 100 caracteres.',
        displayNameError:
          'El nombre y el primer apellido juntos pasan de 100 caracteres: acórtalos.',
        curp: 'CURP (opcional)',
        curpHelp: 'Se guarda cifrada y nunca aparece en la lista ni en la búsqueda.',
        curpError:
          'La CURP lleva 18 caracteres en mayúsculas, con una fecha que exista y su dígito verificador.',
        curpTaken:
          'Ya hay un trabajador con esa CURP en tu organización. Si regresa a trabajar, se registra como reingreso.',
        contact: 'Contacto',
        contactHelp:
          'Con correo o celular, el trabajador puede activar la app. Sin ninguno de los dos, solo marca en un kiosco.',
        email: 'Correo (opcional)',
        emailError: 'Escribe un correo válido, por ejemplo nombre@empresa.mx.',
        phone: 'Celular (opcional)',
        phoneHelp: '10 dígitos, o con + y la lada del país si no es de México.',
        phoneError: 'Escribe los 10 dígitos del celular, o el número con + y la lada del país.',
        kioskOnly: 'Solo marcará en un kiosco',
        kioskWarning:
          'Sin correo ni celular no podrá activar la app ni recibir avisos: solo marcará en un kiosco, con la credencial o el PIN que le entregue RH.',
        kioskError: 'Sin correo ni celular, confirma que solo marcará en un kiosco.',
        minor: 'Si aún no cumple 18 años',
        minorHelp:
          'Solo para quien todavía no los cumple. No se guarda la fecha de nacimiento: solo los días en que cumple 16 y 18.',
        age16Date: 'Día en que cumple 16 (opcional)',
        age16DateError: 'El día en que cumple 16 va después de hoy.',
        majorityDate: 'Día en que cumple 18 (opcional)',
        majorityDateError: 'El día en que cumple 18 va después de hoy.',
        majorityNeeded: 'Quien aún no cumple 16 tampoco cumple 18: escribe también ese día.',
        majorityOrder: 'El día en que cumple 18 va después del día en que cumple 16.',
        employment: 'Relación laboral',
        employer: 'Razón social',
        employerPlaceholder: 'Elige una razón social',
        employerError: 'Elige la razón social.',
        employerGone: 'La razón social que elegiste se desactivó: elige otra.',
        noEmployers:
          'No hay razones sociales activas. Da de alta una antes de registrar trabajadores.',
        employeeNumber: 'Número de empleado',
        employeeNumberHelp:
          'Hasta 32 mayúsculas, dígitos, -, _, . o /. No se repite en la misma razón social.',
        employeeNumberError:
          'El número de empleado lleva de 1 a 32 mayúsculas, dígitos, -, _, . o /.',
        employeeNumberTaken: 'Ya hay un trabajador con ese número en esta razón social.',
        hireDate: 'Fecha de ingreso',
        hireDateError: 'Elige la fecha de ingreso.',
        seniorityDate: 'Antigüedad reconocida desde (opcional)',
        seniorityDateHelp:
          'Si se le reconoce antigüedad de antes del ingreso. Vacía, cuenta desde el ingreso.',
        seniorityDateError: 'La antigüedad reconocida no empieza después del ingreso.',
        payPeriod: 'Periodicidad de pago',
        payPeriods: {
          Weekly: 'Semanal',
          Biweekly14: 'Catorcenal',
          Semimonthly: 'Quincenal',
          Monthly: 'Mensual',
        },
        trusted: 'Es un puesto de confianza',
        assignment: 'Adscripción',
        workSite: 'Centro de trabajo',
        workSitePlaceholder: 'Elige un centro',
        workSiteHelp: 'Los centros activos donde opera la razón social elegida.',
        workSiteError: 'Elige el centro de trabajo.',
        workSiteGone:
          'El centro que elegiste ya no se ofrece: se desactivó o la razón social ya no opera ahí. Elige otro.',
        employerFirst: 'Elige primero la razón social.',
        noSites:
          'La razón social no opera en ningún centro activo. Agrégala a un centro en Centros de trabajo.',
        notAtSite: 'La razón social no opera en ese centro. Agrégala al centro o elige otro.',
        department: 'Área (opcional)',
        noDepartment: 'Sin área',
        departmentGone: 'El área que elegiste se desactivó: elige otra o deja "Sin área".',
        position: 'Puesto (opcional)',
        positionError: 'El puesto lleva hasta 120 caracteres.',
        submit: 'Registrar trabajador',
        cancel: 'Cancelar',
        inactive:
          'La razón social, el centro o el área se desactivaron mientras llenabas el formulario. Elige otros.',
        notFound: 'La razón social, el centro o el área ya no existen. Vuelve a elegirlos.',
        forbidden: {
          title: 'Fuera de tu alcance',
          body: 'No puedes registrar trabajadores en esa razón social, ese centro o esa área.',
        },
      },
      // The record of a worker (UX-078): its tabs that exist so far.
      record: {
        back: 'Volver a Personas',
        number: 'Número {{number}}',
        noEmployment: 'Sin relación laboral',
        notFound: 'Este trabajador no existe.',
        forbidden: {
          title: 'Fuera de tu alcance',
          body: 'Este trabajador o su adscripción están fuera de tu alcance.',
        },
        tabs: {
          label: 'Secciones de la ficha',
          data: 'Datos',
          work: 'Laboral',
          moves: 'Movimientos',
          // "Jornadas (→ UX-055)" of UX-078 (BLK-F1-022 part 22b): a link to the workdays of the person, for whoever reads them (Punch.View).
          workdays: 'Jornada',
        },
        loading: 'Cargando…',
        unread: 'No se pudo leer',
        retry: 'Reintentar',
        retryLabel: 'Volver a leer {{what}}',
        data: {
          title: 'Datos',
          intro:
            'Los datos personales del trabajador. Cada cambio queda en la bitácora con el valor de antes y el de después.',
          displayName: 'Nombre corto (opcional)',
          displayNameHelp:
            'Como aparece en las listas y los avisos. Vacío, es el nombre y el primer apellido.',
          displayNameError: 'El nombre corto lleva hasta 100 caracteres.',
          identifiers: 'Identificadores',
          identifiersHelp:
            'Se guardan cifrados. Nunca aparecen en la lista de Personas ni en la búsqueda.',
          rfc: 'RFC (opcional)',
          rfcError:
            'El RFC de una persona física lleva 13 caracteres: cuatro letras, la fecha de nacimiento (AAMMDD) y la homoclave.',
          nss: 'Número de seguridad social (opcional)',
          nssError: 'El número de seguridad social lleva 11 dígitos.',
          sensitive: 'Dato sensible',
          overtimeRestricted: 'No puede trabajar horas extra',
          overtimeHelp:
            'Por embarazo o lactancia (art. 166 de la LFT). Es un dato sensible: no aparece en la lista ni en los avisos.',
          submit: 'Guardar cambios',
          saved: 'Se guardaron los datos de {{name}}.',
          changed:
            'Alguien cambió los datos de este trabajador mientras los editabas. Recarga para ver lo guardado y vuelve a hacer tu cambio.',
          reload: 'Recargar',
          notFound: 'Este trabajador ya no existe.',
          forbidden: {
            title: 'Fuera de tu alcance',
            body: 'No puedes cambiar los datos de este trabajador.',
          },
        },
        work: {
          title: 'Laboral',
          employment: 'Relación laboral',
          employer: 'Razón social',
          employeeNumber: 'Número de empleado',
          hireDate: 'Fecha de ingreso',
          seniorityDate: 'Antigüedad reconocida desde',
          payPeriod: 'Periodicidad de pago',
          trusted: 'Puesto de confianza',
          yes: 'Sí',
          no: 'No',
          terminationDate: 'Último día laborado',
          minor: 'Menor de edad',
          minorUntil: 'Cumple 18 el {{date}}',
          assignment: 'Adscripción vigente',
          workSite: 'Centro de trabajo',
          department: 'Área',
          noDepartment: 'Sin área',
          position: 'Puesto',
          noPosition: 'Sin puesto',
          since: 'Desde',
          noAssignment: 'Sin adscripción vigente',
          manager: 'Jefe directo',
          noManager: 'Sin jefe directo',
          managerHidden: 'Fuera de tu alcance',
          changeManager: 'Cambiar en Jefes',
          changeAssignment: 'Cambiar adscripción',
          changed: 'Se cambió la adscripción desde el {{date}}.',
          history: {
            title: 'Historial de adscripciones',
            caption: 'Adscripciones de {{name}} con los días de cada una',
            from: 'Desde',
            lastDay: 'Último día',
            noEnd: 'Sin fin',
            status: 'Estado',
            statuses: {
              Upcoming: 'Por empezar',
              Active: 'Vigente',
              Ended: 'Terminada',
            },
          },
        },
        moves: {
          termination: 'Baja',
          intro:
            'La baja cierra la relación laboral el último día laborado. Sus datos y su historial se conservan.',
          terminate: 'Dar de baja',
          lastDay: 'Último día laborado',
          programmed: 'Último día laborado (baja programada)',
          reason: 'Motivo',
          transfer: 'Transferencia a otra razón social',
          terminated: 'Se registró la baja: su último día laborado es el {{date}}.',
          transferring: {
            title: 'Transferencia',
            intro:
              'Pasa al trabajador a otra razón social desde un día: la relación con la actual termina el día anterior y empieza una nueva con la otra. Para cambiar solo el centro, el área o el puesto, usa "Cambiar adscripción" en Laboral.',
            action: 'Transferir a otra razón social',
          },
          rehiring: {
            title: 'Reingreso',
            intro:
              'Si el trabajador regresa, el reingreso abre una relación laboral nueva después del último día laborado. La anterior y su historial se conservan.',
            action: 'Registrar reingreso',
          },
          moved: {
            rehire: 'Se registró el reingreso desde el {{date}}.',
            transfer: 'Se registró la transferencia desde el {{date}}.',
          },
        },
      },
      // The change of the adscription of a worker (UX-078, "Laboral"), with its effective date.
      assignment: {
        back: 'Volver a Laboral',
        title: 'Cambiar la adscripción de {{name}}',
        titleNoName: 'Cambiar la adscripción',
        intro:
          'Elige desde qué día cambia el centro, el área o el puesto. La adscripción vigente termina el día anterior y su historial no se reescribe.',
        validFrom: 'Desde',
        validFromHelp:
          'Después del {{date}}, cuando empezó la adscripción vigente. Puede ser un día que todavía no llega.',
        validFromError: 'Escribe el día en que empieza la adscripción nueva.',
        validFromAfter:
          'La adscripción nueva empieza después del {{date}}, el primer día de la vigente: el historial no se reescribe.',
        validFromTermination:
          'La adscripción nueva empieza a más tardar el {{date}}, el último día laborado.',
        unchanged:
          'La adscripción nueva es igual a la vigente: cambia el centro, el área o el puesto.',
        dateConflict:
          'Alguien cambió la adscripción mientras tanto, o la fecha queda fuera de la relación laboral. Revisa el día con el historial actualizado.',
        inactive:
          'El centro o el área se desactivaron mientras llenabas el formulario. Elige otros.',
        nothingOpen: 'Este trabajador no tiene una adscripción vigente que cambiar.',
        submit: 'Cambiar adscripción',
        cancel: 'Cancelar',
      },
      // The termination of a worker (UX-078, "Movimientos"; RF-ADM-015), with its last day worked and its reason.
      termination: {
        back: 'Volver a Movimientos',
        title: 'Dar de baja a {{name}}',
        titleNoName: 'Dar de baja',
        intro:
          'Elige el último día laborado y el motivo. La relación laboral termina ese día; desde el día siguiente el trabajador ya no está activo.',
        lastDay: 'Último día laborado',
        lastDayHelp:
          'El {{date}} o después: el ingreso o el inicio de la adscripción vigente. Puede ser un día que todavía no llega.',
        lastDayError: 'Escribe el último día laborado.',
        lastDayBefore:
          'La baja va el {{date}} o después: el ingreso o el inicio de la adscripción vigente. El historial no se reescribe.',
        reason: 'Motivo',
        reasonHelp: 'Una categoría para los reportes, no la calificación legal de la baja.',
        reasonPlaceholder: 'Elige el motivo',
        reasonError: 'Elige el motivo de la baja.',
        reasons: {
          Resignation: 'Renuncia',
          Dismissal: 'Despido',
          MutualAgreement: 'Mutuo acuerdo',
          EndOfTerm: 'Fin de contrato por tiempo u obra determinados',
          Retirement: 'Jubilación o pensión',
          Death: 'Fallecimiento',
          Other: 'Otro',
        },
        consequences: {
          title: 'Qué pasa con la baja',
          pickDay: 'Elige el último día laborado para ver qué pasa y desde cuándo.',
          punch: 'Desde el {{date}} ya no puede marcar: no tiene relación laboral vigente.',
          ends: 'Su adscripción, sus equipos, sus grupos de políticas y su jefe directo terminan el {{date}}.',
          scheduled:
            'Si tenía programado entrar a un equipo o a un grupo de políticas después de ese día, esa entrada se descarta: nunca aplicó.',
          reports:
            'Quienes lo tienen como jefe directo se quedan sin jefe desde el {{date}}: asígnales otro en Jefes.',
          kept: 'Sus datos, sus marcajes y el historial de lo que ya aplicó se conservan.',
          final:
            'Una baja registrada no se mueve ni se repite: revisa el día y el motivo antes de darla.',
        },
        dateConflict:
          'La adscripción cambió mientras tanto: la baja va el día de inicio de la vigente o después. Revisa el día con los datos actualizados.',
        alreadyMeanwhile:
          'Alguien registró la baja de este trabajador mientras llenabas el formulario. Vuelve a Movimientos para verla.',
        already: 'Este trabajador ya tiene baja: su último día laborado es el {{date}}.',
        noEmployment: 'Este trabajador no tiene relación laboral que dar de baja.',
        busy: 'Otro cambio de jefes está en curso. Intenta de nuevo en unos segundos.',
        submit: 'Dar de baja',
        cancel: 'Cancelar',
      },
      // The rehire of a worker and their transfer to another employer (UX-078, "Movimientos"; RF-ADM-015): a new relation from a day.
      move: {
        back: 'Volver a Movimientos',
        cancel: 'Cancelar',
        noEmployment: 'Este trabajador no tiene relación laboral.',
        notFound:
          'El trabajador, la razón social, el centro o el área ya no existen. Vuelve a Movimientos.',
        rehire: {
          title: 'Reingreso de {{name}}',
          titleNoName: 'Reingreso',
          intro:
            'Su último día laborado fue el {{date}}. El reingreso abre una relación laboral nueva con su adscripción; la anterior y su historial no cambian.',
          inForce:
            'Este trabajador tiene una relación laboral vigente: un reingreso sigue a una baja. Para pasarlo a otra razón social, usa la transferencia.',
          date: 'Fecha de reingreso',
          dateHelp:
            'Después del {{date}}, el último día laborado. Puede ser un día que todavía no llega.',
          dateError: 'Escribe la fecha de reingreso.',
          dateAfter: 'El reingreso va después del {{date}}, el último día laborado.',
          dateConflict:
            'La baja cambió mientras tanto: el reingreso va después del último día laborado. Revisa el día con los datos actualizados.',
          employer: 'Razón social',
          employeeNumberHelp:
            'El de antes, si regresa a la misma razón social y nadie más lo usa. Hasta 32 mayúsculas, dígitos, -, _, . o /.',
          seniorityHelp:
            'RH decide si reconoce la antigüedad de antes. Vacía, cuenta desde el reingreso.',
          noEmployers:
            'No hay razones sociales activas: activa una antes de registrar el reingreso.',
          submit: 'Registrar reingreso',
          stateChanged:
            'Alguien registró otro movimiento de este trabajador mientras llenabas el formulario: ya tiene una relación laboral vigente. Vuelve a Movimientos para verla.',
        },
        transfer: {
          title: 'Transferir a {{name}} a otra razón social',
          titleNoName: 'Transferir a otra razón social',
          intro:
            'Hoy trabaja para {{employer}}. La relación con ella termina el día anterior a la fecha efectiva y empieza una nueva con la razón social que elijas: los días de antes quedan con la actual.',
          current: 'su razón social actual',
          ended:
            'La relación laboral de este trabajador ya terminó o tiene baja programada: un regreso es un reingreso, no una transferencia.',
          noAdscription: 'Este trabajador no tiene una adscripción vigente que transferir.',
          date: 'Fecha efectiva',
          dateHelp:
            'Después del {{date}}, cuando empezó la adscripción vigente. Puede ser un día que todavía no llega.',
          dateError: 'Escribe la fecha efectiva.',
          dateAfter:
            'La transferencia va después del {{date}}, el primer día de la adscripción vigente: el historial no se reescribe.',
          dateConflict:
            'La adscripción cambió mientras tanto: la transferencia va después del inicio de la vigente. Revisa el día con los datos actualizados.',
          employer: 'Razón social nueva',
          employeeNumberHelp:
            'El número en la razón social nueva. Hasta 32 mayúsculas, dígitos, -, _, . o /.',
          keepSeniority: 'Antigüedad',
          keepSeniorityHelp: 'RH decide si la relación nueva conserva la antigüedad de la actual.',
          keep: 'Conserva la antigüedad de la relación actual',
          restart: 'Empieza su antigüedad en la fecha efectiva',
          keepSeniorityError: 'Elige si conserva la antigüedad.',
          noEmployers:
            'No hay otra razón social activa a la cual transferirlo. Para cambiar solo el centro, usa "Cambiar adscripción" en Laboral.',
          submit: 'Transferir',
          stateChanged:
            'Alguien registró la baja de este trabajador mientras llenabas el formulario: ya no se puede transferir. Vuelve a Movimientos para verla.',
        },
      },
      // The printed invitations (BLK-F1-009 part 9c; RF-ADM-008, 05 §8.4): choose workers in the list, issue their codes and print one sheet each with
      // the code and its QR. The codes exist only on the page that shows them.
      invitations: {
        chooseColumn: 'Elegir',
        choose: 'Elegir a {{name}} para imprimir su invitación',
        notApplicable: 'No aplica',
        selected: '{{count}} trabajador elegido',
        selected_other: '{{count}} trabajadores elegidos',
        print: 'Imprimir invitaciones',
        clear: 'Quitar selección',
        tooMany: 'Se imprimen hasta {{max}} a la vez: quita {{extra}} de la selección.',
        // UX-077 "Activación" (RF-ADM-008 CA2, BLK-F1-009 part 9i-1): who has not activated, to print their invitations again.
        list: {
          title: 'Invitaciones',
          intro:
            'Quién no ha activado su cuenta, empezando por la invitación más antigua. Elige a quién volver a imprimir su invitación: cada hoja nueva anula la anterior.',
          filters: 'Filtros de invitaciones',
          status: 'Estado',
          olderThan: 'Enviadas hace',
          anyDay: 'Cualquier día',
          atLeast: '{{count}} día o más',
          atLeast_other: '{{count}} días o más',
          filterStatuses: {
            Sent: 'Sin activar',
            Expired: 'Vencidas',
            Activated: 'Activadas',
            Revoked: 'Canceladas',
            all: 'Todas',
          },
          statuses: {
            Sent: 'Sin activar',
            Expired: 'Vencida',
            Activated: 'Activada',
            Revoked: 'Cancelada',
          },
          channels: {
            Printed: 'Hoja impresa',
            Email: 'Correo',
            Sms: 'SMS',
          },
          caption: 'Invitaciones de tu alcance',
          choose: 'Elegir a {{name}} para volver a imprimir su invitación',
          name: 'Nombre',
          waiting: 'Tiempo sin activar',
          days: '{{count}} día',
          days_other: '{{count}} días',
          channel: 'Medio',
          sent: 'Enviada',
          expires: 'Vence',
          reminders: 'Recordatorios',
          chooseAll: 'Elegir a todos ({{count}})',
          reprint: 'Volver a imprimir',
          empty: {
            title: 'Nadie lleva 3 días sin activar',
            body: 'Aquí aparece quien recibió su invitación hace 3 días o más y todavía no activa su cuenta.',
          },
          noMatch: {
            title: 'Ninguna invitación coincide',
            body: 'Cambia el estado o los días para ver otras invitaciones.',
          },
        },
        sheets: {
          title: 'Imprimir invitaciones',
          intro:
            'Cada hoja lleva un código de activación nuevo, personal y de un solo uso, que vence en 7 días. El trabajador lo escanea o lo escribe en la app Jornada para activar su cuenta.',
          warning:
            'Si ya habías impreso hojas para estas personas, esas dejan de servir en cuanto generes las nuevas.',
          who: 'Para quién',
          generate: 'Generar las hojas',
          generating: 'Generando…',
          nobody: {
            title: 'No elegiste a nadie',
            body: 'Elige en Personas a quién imprimir su invitación.',
          },
          back: 'Volver a Personas',
          ready: 'Lista la hoja de {{count}} trabajador.',
          ready_other: 'Listas las hojas de {{count}} trabajadores.',
          once: 'Los códigos se muestran solo ahora: si sales de esta página sin imprimir, tendrás que generar otros.',
          printNow: 'Imprimir',
          done: 'Listo',
          failed: 'No se generó ninguna hoja',
          kioskOnly:
            '{{name}} marca solo en el kiosco, sin correo ni celular: no tiene cuenta que activar. Quita a esta persona de la selección y vuelve a intentarlo.',
          terminated:
            '{{name}} tiene la baja registrada: no recibe invitación. Quita a esta persona de la selección y vuelve a intentarlo.',
          activated:
            '{{name}} ya activó su cuenta: no necesita invitación. Quita a esta persona de la selección y vuelve a intentarlo.',
          someone: 'Uno de los trabajadores',
          notFound: 'Uno de los trabajadores ya no existe. Vuelve a Personas y elige de nuevo.',
          forbidden:
            'Uno de los trabajadores ya no está en tu alcance. Vuelve a Personas y elige de nuevo.',
          concurrent: 'Otra impresión de estas invitaciones terminó antes. Vuelve a intentarlo.',
          rejected:
            'La selección no se pudo imprimir tal como está. Vuelve a Personas y elige de nuevo.',
          sheet: {
            label: 'Invitación de {{name}}',
            heading: 'Activa tu cuenta de Jornada',
            employeeNumber: 'Número de empleado',
            code: 'Código de activación',
            qr: 'Código QR de activación de {{name}}',
            expires: 'Vence el {{date}} a las {{time}} ({{zone}}).',
            step1: 'Instala la app Jornada en tu celular.',
            step2:
              'Toca «Activar mi cuenta» y escanea este código QR, o escribe el código y tu número de empleado.',
            step3: 'Sigue los pasos para confirmar que eres tú y elegir cómo entrar.',
            personal: 'Este código es personal y sirve una sola vez. No lo compartas.',
          },
        },
        // The invitations by e-mail (BLK-F1-009 part 9e-2; RF-ADM-008, 05 §8.4 step 1, D58): "Invitar por correo" in the record and in the list of the
        // workers, and "Reenviar" in the list of the invitations. The API answers no code: only the e-mail carries it.
        email: {
          invite: 'Invitar por correo',
          inviteColumn: 'Invitar por correo',
          inviteRow: 'Invitar',
          inviteRowLabel: 'Invitar por correo a {{name}}',
          noEmail:
            'No tiene correo en sus datos: agrégalo en Datos para invitarlo por correo, o imprime su invitación desde Personas.',
          inviteDialog: {
            title: '¿Invitar por correo a {{name}}?',
            body: 'Le enviaremos un correo, a la dirección de sus datos, con un código de activación nuevo, personal y de un solo uso, que vence en 7 días. Si tenía otra invitación sin activar, ese código deja de servir.',
            confirm: 'Enviar invitación',
          },
          resendColumn: 'Reenviar por correo',
          resendRow: 'Reenviar',
          resendRowLabel: 'Reenviar por correo la invitación de {{name}}',
          resendAll: 'Reenviar por correo a todos ({{count}})',
          resendTooMany: 'Se reenvían hasta {{max}} a la vez: filtra por más días para ver menos.',
          resendDialog: {
            title: '¿Reenviar por correo la invitación de {{name}}?',
            titleMany: '¿Reenviar por correo {{count}} invitaciones?',
            body: 'Recibirá un correo con un código de activación nuevo, que vence en 7 días; el código anterior deja de servir.',
            bodyMany:
              'Cada trabajador recibirá un correo con un código de activación nuevo, que vence en 7 días; el código anterior deja de servir.',
            confirm: 'Reenviar invitación',
            confirmMany: 'Reenviar {{count}} invitaciones',
          },
          resultLabel: 'Resultado del envío por correo',
          invited:
            'Listo: pedimos el correo de invitación de {{name}}. Debería llegarle en unos minutos.',
          resent:
            'Listo: pedimos reenviar por correo la invitación de {{name}}. Debería llegarle en unos minutos, con un código nuevo.',
          resentMany:
            'Listo: pedimos reenviar por correo {{count}} invitaciones. Cada correo debería llegar en unos minutos, con un código nuevo.',
          applied:
            'Ya se había pedido el correo, pero su respuesta se perdió. Mostramos los datos al día.',
          retry: 'Intentar de nuevo',
          printInstead: 'Imprimir su invitación',
          printInsteadMany: 'Imprimir sus invitaciones',
          someone: 'uno de los trabajadores',
          // 401 ReauthenticationRequired: the sign-in that confirms the identity, back to this page.
          reauth: {
            title: 'Confirma tu identidad',
            expired:
              'No se pidió el correo: tu confirmación de identidad venció. Confírmala y vuelve a pedirlo.',
          },
          // 09 §2.5 "Sesión vencida": any other 401 (the session of the browser ended), a plain sign-in back to this page.
          session: {
            title: 'Tu sesión terminó',
            expired:
              'No se pidió el correo: tu sesión terminó. Vuelve a entrar; regresarás a esta página.',
            action: 'Volver a entrar',
          },
          failure: {
            offline:
              'No sabemos si se pidió: no hubo conexión. Intenta de nuevo; se enviará lo mismo y no se pedirá dos veces.',
            serverError:
              'No sabemos si se pidió: el servidor no respondió bien. Intenta de nuevo; se enviará lo mismo y no se pedirá dos veces.',
            running: 'Todavía se está procesando. Intenta de nuevo en unos segundos.',
            channelOff:
              'No se envió: el envío por correo todavía no está disponible. Imprime la invitación: el trabajador escanea la hoja o escribe el código en la app.',
            kioskOnly:
              'No se envió: {{name}} marca solo en el kiosco, sin correo ni celular, así que no tiene cuenta que activar.',
            withoutEmail:
              'No se envió: {{name}} no tiene correo en sus datos. Agrégalo en su ficha o imprime su invitación.',
            sentRecently:
              'No se envió: {{name}} recibió un correo de invitación hace unos minutos. Espera a que le llegue antes de pedir otro.',
            terminated: 'No se envió: {{name}} tiene la baja registrada y no recibe invitación.',
            activated: 'No se envió: {{name}} ya activó su cuenta y no necesita invitación.',
            revoked:
              'No se envió: la invitación de {{name}} ya no está abierta; se canceló o se reemplazó por otra. Mostramos las invitaciones al día.',
            notByEmail:
              'No se envió: la invitación de {{name}} no salió por correo. Vuelve a imprimirla, o invítalo por correo desde Personas.',
            changed:
              'No se envió: la invitación cambió mientras tanto. Mostramos los datos al día.',
            forbidden:
              'No se envió: {{name}} no está en tu alcance, o no tienes permiso para invitar.',
            notFound:
              'No se envió: el trabajador o la invitación ya no existe. Mostramos los datos al día.',
            invalid:
              'No se envió: la solicitud no es válida. Recarga la página e intenta de nuevo.',
            failed: 'No se envió. Intenta de nuevo más tarde.',
          },
        },
      },
    },
    // The page of the settings (09 §3.5, BLK-F1-008 part 8b): the screens the person configures, each with what it is for.
    // UX-098, "Roles y usuarios" (RF-ADM-011, BLK-F1-008 part 8g-2): the people of the tenant with their roles as chips, and the roles of one person
    // with their history. Assigning and revoking arrive with part 8g-3.
    roles: {
      title: 'Roles y usuarios',
      intro:
        'Las personas de tu organización con sus roles vigentes o programados, el estado de su cuenta y si tienen segundo factor. Abre a una persona para ver su historial de roles.',
      filters: {
        label: 'Filtros de personas',
        search: 'Buscar persona',
        searchHelp: 'El inicio del nombre o de uno de sus apellidos.',
        status: 'Estado de la cuenta',
        statuses: {
          Active: 'Activas',
          Invited: 'Invitadas',
          Suspended: 'Suspendidas',
          Revoked: 'Revocadas',
          all: 'Todas',
        },
      },
      list: {
        caption: 'Personas de tu organización con sus roles',
        name: 'Persona',
        roles: 'Roles',
        status: 'Cuenta',
        mfa: 'Segundo factor',
        more: 'Ver más personas',
      },
      empty: {
        title: 'No hay personas activas',
        body: 'Las personas aparecen aquí cuando activan su cuenta.',
      },
      noMatch: {
        title: 'Nadie coincide con los filtros',
        body: 'Cambia la búsqueda o el estado de la cuenta.',
      },
      namesError: {
        title: 'No pudimos leer los nombres de los alcances',
        body: 'Los roles se muestran sin el nombre de su razón social, centro, área o equipo. Intenta de nuevo.',
      },
      names: {
        Employee: 'Trabajador',
        HrGeneralist: 'RH',
        TenantAdmin: 'Administrador',
        Payroll: 'Nómina',
        Auditor: 'Auditor',
        DeviceAdmin: 'Admin. de dispositivos',
        ExecutiveViewer: 'Dirección',
      },
      scopes: {
        Tenant: 'Toda la organización',
        Self: 'Sus propios registros',
        Employer: 'Razón social {{name}}',
        WorkSite: 'Centro {{name}}',
        Department: 'Área {{name}}',
        Team: 'Equipo {{name}}',
      },
      loadingName: 'cargando…',
      unreadName: 'sin leer',
      unknownName: 'no disponible',
      chip: {
        from: 'desde el {{date}}',
        until: 'hasta el {{date}}',
        between: 'del {{from}} al {{to}}',
      },
      noRoles: 'Sin roles',
      membership: {
        Active: 'Activa',
        Invited: 'Invitada',
        Suspended: 'Suspendida',
        Revoked: 'Revocada',
      },
      assignmentStatus: {
        Active: 'Vigente',
        Scheduled: 'Programado',
        Ended: 'Terminado',
        Revoked: 'Revocado',
      },
      mfa: {
        on: 'Activo',
        off: 'Sin segundo factor',
      },
      record: {
        back: 'Volver a roles y usuarios',
        notFound: 'Esta persona no pertenece a tu organización.',
        status: 'Cuenta',
        mfa: 'Segundo factor',
        worker: 'Trabajador',
        noWorker: 'Sin trabajador vinculado',
        openWorker: 'Ver su ficha de trabajador',
        linkedWorker: 'Vinculado a un trabajador',
        current: 'Roles vigentes y programados',
      },
      history: {
        title: 'Historial de roles',
        intro:
          'Todas las asignaciones de la persona, también las terminadas y las revocadas, para la revisión de accesos. Las más recientes primero.',
        caption: 'Historial de roles de {{name}}',
        role: 'Rol',
        scope: 'Alcance',
        from: 'Desde',
        to: 'Hasta',
        noEnd: 'Sin fecha de término',
        status: 'Estado',
        revokedOn: 'Revocado el {{date}}',
        empty: 'Esta persona no ha tenido roles.',
        actions: 'Acciones',
      },
      reauth: {
        title: 'Confirma tu identidad para cambiar roles',
        body: 'Asignar o revocar un rol pide que hayas iniciado sesión hace poco. Confirma tu identidad y vuelve a esta página.',
        expired:
          'Tu confirmación de identidad venció antes de guardar, así que no se cambió nada. Confírmala de nuevo y vuelve a intentarlo.',
      },
      busy: 'Otro cambio de roles de tu organización está en curso. Intenta de nuevo en unos segundos.',
      assign: {
        title: 'Asignar un rol',
        intro:
          'El rol da sus permisos solo dentro de su alcance y solo en sus días. Empieza hoy o después: la historia de los accesos no se reescribe.',
        role: 'Rol',
        rolePlaceholder: 'Elige un rol',
        roleError: 'Elige un rol.',
        scope: 'Alcance',
        scopeError: 'Elige el alcance que toma el rol.',
        scopeTypes: {
          Tenant: 'Toda la organización',
          Self: 'Sus propios registros',
          Employer: 'Una razón social',
          WorkSite: 'Un centro de trabajo',
          Department: 'Un área',
          Team: 'Un equipo',
        },
        units: {
          Employer: 'Razón social',
          WorkSite: 'Centro de trabajo',
          Department: 'Área',
          Team: 'Equipo',
        },
        unitPlaceholder: 'Elige una opción',
        unitError: 'Elige la unidad del alcance.',
        unitsLoading: 'Cargando las opciones…',
        unitsError: 'No pudimos leer las opciones. Intenta de nuevo.',
        validFrom: 'Primer día',
        validFromHelp: 'Hoy o después.',
        validFromError: 'El primer día es hoy o después.',
        validTo: 'Último día',
        validToHelp: 'Opcional: sin último día, el rol sigue hasta que se revoque.',
        validToAuditorHelp: 'El auditor siempre lleva un último día.',
        validToError: 'Escribe una fecha válida.',
        validToRequired: 'El auditor lleva un último día.',
        validToBefore: 'El último día no va antes del primero.',
        submit: 'Asignar rol',
        done: 'Asignaste {{role}} · {{scope}} a {{name}}.',
        doneFrom: 'Asignaste {{role}} · {{scope}} a {{name}} desde el {{date}}.',
        overlap:
          'Esa persona ya tiene ese rol con ese alcance en alguno de esos días, o el primer día ya pasó. Revisa sus roles, que ya se actualizaron.',
        notFound: {
          title: 'No se puede asignar',
          body: 'La persona ya no pertenece a tu organización, o la unidad elegida ya no existe. Revisa los datos, que ya se actualizaron.',
        },
        forbidden: {
          title: 'Sin permiso para asignar roles',
          body: 'Solo quien administra los roles puede asignarlos.',
        },
      },
      revoke: {
        action: 'Revocar',
        actionLabel: 'Revocar {{role}} · {{scope}}',
        title: '¿Revocar {{role}} · {{scope}}?',
        body: 'Desde este momento el rol deja de dar acceso a {{name}}, digan lo que digan sus fechas. La asignación queda en el historial para la revisión de accesos.',
        confirm: 'Revocar rol',
        cancel: 'Cancelar',
        done: 'Revocaste {{role}} · {{scope}} de {{name}}.',
        changed:
          'No se puede revocar: ya está revocado o ya terminó. Revisa el historial, que ya se actualizó.',
        lastAdmin:
          'No se puede revocar: puede ser el único administrador vigente y con acceso de tu organización (asigna otro antes), o ya está revocado. Revisa el historial, que ya se actualizó.',
        notFound: 'Esa asignación ya no existe. Revisa el historial, que ya se actualizó.',
        forbidden: {
          title: 'Sin permiso para revocar roles',
          body: 'Solo quien administra los roles puede revocarlos.',
        },
      },
    },
    // UX-090, minimal (BLK-F1-008 part 8h): the steps to operate and the list "Listo para operar" (RF-ADM-001 CA2).
    // UX-097, the agreement of the electronic record of each employer, its versions and the data processing agreement of the tenant (PRV-001;
    // BLK-F1-020 part 20i-1), and the progress of its acceptance with the acceptance on paper, CCT or regulation (part 20i-2). The privacy notice of
    // each employer (part 20i-3) is `privacyNotices`, below.
    agreements: {
      title: 'Convenio de registro electrónico',
      intro:
        'Cada razón social acuerda con sus trabajadores cómo se registra la jornada (art. 132 fr. XXXIV LFT). El convenio solo se publica con todas sus secciones obligatorias, y cada versión publicada queda fija con su huella.',
      newAgreement: 'Nuevo convenio',
      tabs: {
        label: 'Secciones del convenio',
        agreements: 'Convenios',
        privacyNotices: 'Aviso de privacidad',
        dpa: 'Contrato de encargo',
      },
      list: {
        caption: 'El convenio de cada razón social con su estado y su versión vigente',
        employer: 'Razón social',
        agreement: 'Convenio',
        status: 'Estado',
        version: 'Versión vigente',
        actions: 'Acciones',
        none: 'Sin convenio',
        noVersion: 'Ninguna',
        versionValue: 'Versión {{number}} · {{date}}',
        inactive: '{{name}} (inactiva)',
        open: 'Abrir',
        openFor: 'Abrir el convenio de {{name}}',
        create: 'Crear el convenio',
        createFor: 'Crear el convenio de {{name}}',
      },
      statuses: {
        missing: 'Sin convenio',
        noVersion: 'Sin versión vigente',
        draft: 'Borrador sin publicar',
        inForce: 'Vigente',
        inForceWithDraft: 'Vigente, con cambios sin publicar',
      },
      empty: {
        title: 'Todavía no hay razones sociales',
        body: 'El convenio es de cada razón social: da de alta una primero.',
        action: 'Agregar una razón social',
      },
      new: {
        title: 'Nuevo convenio',
        intro:
          'Elige la razón social y el título. Después redactas el borrador con sus secciones obligatorias.',
        employer: 'Razón social',
        employerHelp: 'Solo las razones sociales activas que todavía no tienen convenio.',
        noEmployers: 'Todas las razones sociales activas ya tienen convenio.',
        choose: 'Elige una razón social',
        employerError: 'Elige la razón social del convenio.',
        name: 'Título',
        nameDefault: 'Convenio de registro electrónico de jornada',
        nameError: 'Escribe un título de hasta 200 caracteres.',
        submit: 'Crear convenio',
        cancel: 'Cancelar',
        duplicate:
          'Esa razón social ya tiene un convenio. Ábrelo desde la lista para editar su borrador.',
        notFound: 'Esa razón social ya no existe. Elige otra.',
      },
      editor: {
        back: 'Volver a los convenios',
        notFound: 'El convenio no existe o ya no está disponible.',
        employer: 'Razón social: {{name}}',
        employerUnknown: 'no se pudo leer',
        inForce: 'Versión vigente: {{number}}, publicada el {{date}}.',
        noVersion: 'Todavía no hay una versión publicada.',
        created:
          'Creaste el convenio. Escribe el borrador con sus secciones obligatorias y guárdalo.',
        form: {
          label: 'Borrador del convenio',
          name: 'Título',
          nameError: 'Escribe un título de hasta 200 caracteres.',
          format: {
            label: 'Formato del texto',
            heading: 'Título de sección',
            list: 'Elemento de lista',
            bold: 'Negritas',
          },
          draft: 'Texto del convenio',
          draftHelp:
            'Formato: ## al inicio de una línea para el título de una sección, - para un elemento de lista y **texto** para negritas. Cada sección obligatoria termina su título con su clave, por ejemplo {#medio-electronico}.',
          draftError: 'Escribe el texto del convenio, de hasta 200,000 caracteres.',
          empty: 'No hay un borrador en preparación.',
          startFromSections: 'Empezar con las secciones obligatorias',
          startFromVersion: 'Empezar desde el texto de la versión {{number}}',
          unknownVariables:
            'El texto usa variables que el convenio no tiene: {{names}}. Corrígelas o quítalas: así no se puede guardar.',
          unavailableVariables:
            'El texto usa variables que todavía no se pueden llenar: {{names}}. Se puede guardar, pero no publicar.',
          save: 'Guardar borrador',
          discard: 'Descartar los cambios',
          unsaved: 'Tienes cambios sin guardar.',
          saved: 'Guardaste el borrador. La lista de secciones ya es la del texto guardado.',
        },
        variables: {
          heading: 'Variables',
          help: 'Se insertan donde está el cursor y se reemplazan por su valor al publicar.',
          insert: 'Insertar {{key}}: {{description}}',
          unavailableHeading: 'Todavía no disponibles',
          unavailableHelp:
            'Su valor todavía no se puede llenar por razón social: escribe ese texto directamente. Un borrador que las usa se guarda, pero no se publica.',
        },
        sections: {
          heading: 'Secciones obligatorias',
          progress: '{{done}} de {{total}} completas',
          stale: 'La lista es del borrador guardado: guarda para revisar tus cambios.',
          done: 'Completa',
          missing: 'Falta',
          add: 'Agregar',
          addSection: 'Agregar la sección {{name}} al final del texto',
          help: 'Una sección cuenta cuando su título termina con su clave, como {#medio-electronico}, y tiene texto debajo.',
        },
        publish: {
          heading: 'Publicar',
          button: 'Publicar',
          ready: 'El borrador guardado tiene todas las secciones obligatorias.',
          reasons: {
            unsaved: 'Guarda los cambios antes de publicar.',
            noDraft: 'No hay un borrador guardado que publicar.',
            sections: 'Para publicar, completa las secciones obligatorias que faltan.',
            variables: 'Para publicar, quita las variables que todavía no se pueden llenar.',
          },
          first:
            'Es la primera versión: todas las personas de la razón social tendrán que aceptarla.',
          question: '¿Es un cambio sustancial?',
          questionHelp: 'Todas las personas tendrán que aceptarlo de nuevo.',
          yes: 'Sí, es sustancial: todas las personas tendrán que aceptarlo de nuevo',
          no: 'No, es un cambio menor: las aceptaciones de la versión anterior siguen valiendo',
          answerError: 'Indica si el cambio es sustancial.',
          confirm: 'Publicar la versión {{number}}',
          cancel: 'Cancelar',
          publishedSubstantial:
            'Publicaste la versión {{number}}. Todas las personas de la razón social tendrán que aceptarla.',
          publishedMinor:
            'Publicaste la versión {{number}} como cambio menor: las aceptaciones anteriores siguen valiendo.',
        },
        failures: {
          changed:
            'Otra persona cambió el convenio mientras lo editabas, y no se guardó nada. Tu texto sigue en el editor: carga lo guardado y vuelve a guardar sobre esa versión, o descarta tus cambios.',
          reload: 'Cargar lo guardado',
          reloadFailed:
            'No se pudo cargar lo guardado. Tu texto sigue en el editor; vuelve a intentarlo.',
          sections:
            'El texto que se publicaría no tiene todas las secciones obligatorias. Revisa la lista.',
          variables:
            'El borrador usa variables que todavía no se pueden llenar. Escribe ese texto directamente y guarda.',
          noDraft:
            'Ya no hay un borrador que publicar; quizá otra persona lo publicó. Revisa las versiones.',
        },
        preview: {
          heading: 'Vista previa en celular',
          help: 'Así se lee en un celular mientras escribes. Las variables muestran su valor o, entre corchetes, lo que contendrán.',
          frame: 'Vista previa del convenio en un celular',
          empty: 'El borrador está vacío.',
        },
      },
      versions: {
        heading: 'Versiones publicadas',
        caption: 'Las versiones publicadas del convenio, de la más reciente a la más antigua',
        none: 'Todavía no hay versiones publicadas.',
        number: 'Versión',
        publishedAt: 'Publicada (hora de la Ciudad de México)',
        substantial: 'Cambio sustancial',
        status: 'Estado',
        sha: 'Huella SHA-256',
        actions: 'Acciones',
        yes: 'Sí',
        no: 'No',
        view: 'Ver el texto',
        viewVersion: 'Ver el texto de la versión {{number}}',
        statuses: {
          Published: 'Vigente',
          Superseded: 'Sustituida',
          Retired: 'Retirada',
        },
      },
      version: {
        title: 'Versión {{number}} del convenio',
        sha: 'Huella SHA-256 del texto',
        text: 'Texto publicado',
        frame: 'Texto de la versión {{number}} en un celular',
        back: 'Volver al convenio',
        notFound: 'Esa versión del convenio no existe.',
      },
      // The progress of the acceptance among the workers of the employer (RF-ADM-013 CA1, RN-168; 07: GET /agreements/{id}/acceptance-progress;
      // BLK-F1-020 part 20i-2).
      progress: {
        title: 'Avance de la aceptación del convenio',
        open: 'Ver el avance de la aceptación',
        listLink: 'Avance',
        openFor: 'Ver el avance de la aceptación del convenio de {{name}}',
        intro:
          'Las personas con relación laboral vigente hoy en la razón social y a tu alcance, con su estado ante el convenio. No aceptarlo no impide registrar la jornada. El estado cambia un momento después de publicar una versión.',
        noVersion: 'No hay una versión vigente: nadie tiene una versión por aceptar.',
        sha: 'Huella SHA-256 de la versión vigente',
        back: 'Volver al convenio',
        summary: {
          heading: 'Avance',
          share: '{{percent}} aceptado',
          shareDetail: '{{accepted}} de {{workers}} personas no tienen nada por aceptar.',
          help: 'Los totales cuentan a todas las personas a tu alcance, sin importar el filtro de la lista.',
          workers: 'Personas',
          accepted: 'Aceptaron',
          withoutAgreement: 'Sin convenio aceptado',
          pendingReacceptance: 'Deben aceptar de nuevo',
          declined: 'Rechazaron',
          nobody:
            'Nadie a tu alcance tiene hoy una relación laboral vigente con esta razón social.',
        },
        statuses: {
          Accepted: 'Aceptó',
          PendingReacceptance: 'Debe aceptar de nuevo',
          Declined: 'Rechazó',
        },
        filters: {
          label: 'Filtrar el avance',
          status: 'Estado',
          all: 'Todos los estados',
        },
        list: {
          caption: 'Las personas de la razón social con su estado ante el convenio',
          number: 'Número',
          name: 'Nombre',
          status: 'Estado',
          accepted: 'Versión aceptada',
          pending: 'Versión por aceptar',
          actions: 'Acciones',
          none: 'Ninguna',
          unnamed: 'Sin nombre',
          record: 'Registrar aceptación',
          recordFor: 'Registrar la aceptación en papel, CCT o reglamento de {{name}}',
          updating: 'Se está actualizando; vuelve a cargar en un momento.',
          more: 'Ver más',
          noMatch: 'Nadie está en ese estado.',
        },
      },
      // The acceptance on paper, CCT or regulation that HR registers (RN-189, RN-161; 07: POST /employees/{employeeId}/agreement-acceptances;
      // BLK-F1-020 part 20i-2).
      record: {
        title: 'Registrar la aceptación de {{who}}',
        who: '{{name}} (número {{number}})',
        whoUnnamed: 'la persona con número {{number}}',
        version: 'Versión {{number}} del convenio, publicada el {{date}}.',
        sha: 'Huella SHA-256 del texto',
        intro:
          'Para quien aceptó el convenio en un papel firmado, por una cláusula del contrato colectivo o por el reglamento interior de trabajo.',
        channel: 'Medio de la aceptación',
        channelError: 'Elige el medio de la aceptación.',
        channels: {
          Paper: 'Papel firmado',
          Cct: 'Cláusula del contrato colectivo (CCT)',
          InternalRegulation: 'Reglamento interior de trabajo',
        },
        reference: 'Referencia',
        referenceHelp:
          'Dónde consta la aceptación, en una línea de hasta 200 caracteres: dónde se archiva el papel firmado (por ejemplo, expediente 1043 del archivo de RH), la cláusula del contrato colectivo (CCT 2026, cláusula 14) o el artículo del reglamento interior (artículo 22).',
        referenceError: 'Escribe la referencia en una sola línea, de hasta 200 caracteres.',
        confirm:
          'Confirmo que el documento que respalda la aceptación es de la versión {{number}} del convenio.',
        confirmError: 'Confirma que el documento es de la versión {{number}} del convenio.',
        evidence:
          'Queda registrado quién la registró, cuándo, la versión, la huella del texto y la dirección IP, encadenado en el registro de la persona. No se puede deshacer.',
        counts: 'La aceptación cuenta desde que la registras, no desde el día en que se firmó.',
        scan: 'Por ahora se guarda la referencia; el documento escaneado se podrá adjuntar cuando exista la carga de archivos.',
        submit: 'Registrar la aceptación',
        cancel: 'Cancelar',
        close: 'Cerrar',
        done: 'Registraste la aceptación de {{who}} de la versión {{number}} ({{channel}}) el {{date}} a las {{time}}, hora de la Ciudad de México.',
        failures: {
          notFound:
            'No se registró nada: la persona ya no está a tu alcance o la versión ya no existe. El avance se volvió a cargar.',
          notPending:
            'No se registró nada: la persona ya no tiene esta versión por aceptar (quizá ya la aceptó o se publicó otra) o ya no tiene una relación laboral vigente con esta razón social. El avance se volvió a cargar.',
          mismatch:
            'No se registró nada: la huella no coincide con el texto de la versión. El avance se volvió a cargar; revisa que el documento sea de la versión vigente.',
          forbidden: {
            title: 'No puedes registrar esta aceptación',
            body: 'Tu rol no permite registrar aceptaciones de esta persona, o ya no está a tu alcance.',
          },
        },
      },
    },
    // The data processing agreement of the tenant (PRV-001; 07: GET /dpa and POST /dpa/accept), and why a capture of workers waits for it.
    dpa: {
      title: 'Contrato de encargo del tratamiento de datos',
      intro:
        'Tu organización es la responsable de los datos personales de sus trabajadores, y Jornada los trata por su encargo. Mientras nadie acepte la versión vigente de este contrato, no se pueden dar de alta trabajadores ni enviarles invitaciones.',
      pending: 'Sin aceptar',
      acceptedBadge: 'Aceptado',
      version: 'Versión',
      sha: 'Huella SHA-256 del texto',
      text: 'Texto del contrato',
      accepted: {
        title: 'Contrato aceptado',
        body: 'Lo aceptó {{name}} ({{role}}) el {{date}} a las {{time}}, hora de la Ciudad de México.',
      },
      form: {
        heading: 'Aceptar en nombre de la organización',
        name: 'Nombre de quien firma',
        nameError: 'Escribe el nombre de quien firma, de hasta 200 caracteres.',
        role: 'Cargo',
        roleHelp: 'Por ejemplo, representante legal.',
        roleError: 'Escribe el cargo de quien firma, de hasta 100 caracteres.',
        read: 'Leí el contrato completo y lo acepto en nombre de mi organización.',
        readError: 'Confirma que leíste el contrato y lo aceptas.',
        evidence:
          'Queda registrado quién lo aceptó, cuándo, la versión, la huella del texto y la dirección IP.',
        submit: 'Aceptar el contrato',
      },
      done: 'Aceptaste el contrato de encargo. Ya se pueden dar de alta trabajadores y enviarles invitaciones.',
      mismatch:
        'El contrato cambió mientras lo leías y no se aceptó. Vuelve a cargarlo, léelo y acéptalo.',
      concurrent:
        'Otra persona administradora lo aceptó al mismo tiempo. Vuelve a cargarlo para ver su aceptación.',
      reload: 'Volver a cargar el contrato',
      reloadFailed:
        'No se pudo cargar el contrato. Lo que escribiste sigue en el formulario; vuelve a intentarlo.',
    },
    dpaNotice: {
      title: 'Falta aceptar el contrato de encargo',
      refused:
        'Mientras tu organización no acepte el contrato de encargo del tratamiento de datos, no se pueden dar de alta trabajadores ni enviarles invitaciones. No se guardó nada.',
      pending:
        'Tu organización todavía no acepta el contrato de encargo del tratamiento de datos. Hasta entonces no se pueden dar de alta trabajadores ni enviarles invitaciones.',
      action: 'Revisar y aceptar el contrato de encargo',
      askAdmin:
        'Pide a una persona administradora de tu organización que lo acepte en Configuración.',
    },
    // UX-097, the privacy notice of each employer (RF-ADM-014, PRV-004, PRV-007, PRV-036; 07: /privacy-notices; BLK-F1-020 part 20i-3): the full notice
    // of art. 15 and the simplified one, the contact of the data without which neither is published, and their versions, numbered by kind. The editor
    // shares the variables, the sections, the preview and the columns of the versions of `agreements`.
    privacyNotices: {
      title: 'Aviso de privacidad',
      intro:
        'Cada razón social informa a sus trabajadores cómo trata sus datos personales: el aviso integral, con las seis secciones del art. 15 de la LFPDPPP, y el simplificado, que la persona ve antes de su primer registro. Ninguno se publica sin el contacto de datos personales, y cada versión publicada queda fija con su huella.',
      newNotice: 'Nuevo aviso',
      kinds: {
        Full: 'Aviso integral',
        Simplified: 'Aviso simplificado',
      },
      // The name of a kind inside a sentence ("la versión 2 del aviso integral").
      kindsInline: {
        Full: 'aviso integral',
        Simplified: 'aviso simplificado',
      },
      list: {
        caption:
          'El aviso de privacidad de cada razón social con su estado, sus borradores y la versión vigente de cada aviso',
        employer: 'Razón social',
        status: 'Estado',
        drafts: 'Borradores',
        full: 'Integral vigente',
        simplified: 'Simplificado vigente',
        actions: 'Acciones',
        noVersion: 'Ninguna',
        versionValue: 'Versión {{number}} · {{date}}',
        inactive: '{{name}} (inactiva)',
        open: 'Abrir',
        openFor: 'Abrir el aviso de privacidad de {{name}}',
        create: 'Crear el aviso',
        createFor: 'Crear el aviso de privacidad de {{name}}',
        draftValues: {
          both: 'Integral y simplificado',
          full: 'Integral',
          simplified: 'Simplificado',
          none: 'Ninguno',
        },
      },
      statuses: {
        missing: 'Sin aviso',
        noContact: 'Falta el contacto de datos',
        noVersion: 'Sin versión vigente',
        onlyFull: 'Vigente solo el integral',
        onlySimplified: 'Vigente solo el simplificado',
        inForce: 'Vigentes los dos',
      },
      empty: {
        title: 'Todavía no hay razones sociales',
        body: 'El aviso de privacidad es de cada razón social: da de alta una primero.',
        action: 'Agregar una razón social',
      },
      contact: {
        label: 'Contacto de datos personales',
        help: 'La persona o el departamento que atiende los datos personales y cómo contactarlo, por ejemplo un correo o un teléfono. Aparece en los dos avisos, y sin él no se publica ninguno (art. 29 LFPDPPP).',
        error: 'Escribe el contacto de datos personales en una línea de hasta 400 caracteres.',
      },
      new: {
        title: 'Nuevo aviso de privacidad',
        intro:
          'Elige la razón social. El producto genera los dos borradores, el integral con las seis secciones del art. 15 y el simplificado, con marcadores donde va el texto que escribe tu organización: lo que el producto todavía no puede llenar se reemplaza con su texto antes de publicar.',
        employer: 'Razón social',
        employerHelp: 'Solo las razones sociales activas que todavía no tienen aviso.',
        noEmployers: 'Todas las razones sociales activas ya tienen aviso.',
        choose: 'Elige una razón social',
        employerError: 'Elige la razón social del aviso.',
        contactOptional: 'Puedes capturarlo después, pero sin él no se publica ningún aviso.',
        submit: 'Crear el aviso',
        cancel: 'Cancelar',
        duplicate:
          'Esa razón social ya tiene un aviso de privacidad. Ábrelo desde la lista para editar sus borradores.',
        notFound: 'Esa razón social ya no existe. Elige otra.',
      },
      editor: {
        title: 'Aviso de privacidad de {{name}}',
        back: 'Volver a los avisos de privacidad',
        notFound: 'El aviso de privacidad no existe o ya no está disponible.',
        inForce: '{{kind}}: versión {{number}} vigente, publicada el {{date}}.',
        noVersion: '{{kind}}: todavía no hay una versión publicada.',
        created:
          'Creaste el aviso con los dos borradores que genera el producto. Captura el contacto de datos, escribe tu texto en lugar de las variables que todavía no se pueden llenar y guarda.',
        form: {
          label: 'Contacto de datos y borradores del aviso',
          contactCleared: 'Si lo borras y guardas, el aviso se queda sin contacto.',
          kind: 'Borrador que editas',
          kindHelp: {
            Full: 'El aviso completo, con las seis secciones del art. 15. La persona lo consulta desde el simplificado.',
            Simplified:
              'El aviso breve que la persona ve antes de su primer registro, con el enlace al integral.',
          },
          draft: 'Texto del {{kind}}',
          draftHelp:
            'Formato: ## al inicio de una línea para el título de una sección, - para un elemento de lista y **texto** para negritas. Cada sección del art. 15 termina su título con su clave, por ejemplo {#finalidades}.',
          draftError: 'El texto del {{kind}} tiene a lo más 200,000 caracteres.',
          empty:
            'No hay un borrador del {{kind}} en preparación. Si guardas así, este aviso se queda sin borrador.',
          startFromSections: 'Empezar con las secciones del art. 15',
          startFromVersion: 'Empezar desde el texto de la versión {{number}}',
          startFromVersionHelp:
            'El texto publicado ya lleva escritos la razón social y el contacto: si quieres que se llenen solos al publicar, cámbialos por sus variables.',
          unknownVariables:
            'El texto usa variables que el aviso no tiene: {{names}}. Corrígelas o quítalas: así no se puede guardar.',
          unavailableVariables:
            'El texto usa variables que todavía no se pueden llenar: {{names}}. Se puede guardar, pero no publicar.',
          save: 'Guardar',
          discard: 'Descartar los cambios',
          unsaved: 'Tienes cambios sin guardar.',
          saved:
            'Guardaste el contacto y los dos borradores. La lista de secciones ya es la del texto guardado.',
        },
        sections: {
          help: 'Una sección cuenta cuando su título termina con su clave, como {#finalidades}, y tiene texto debajo.',
          simplified:
            'El aviso simplificado no tiene secciones obligatorias propias: remite al integral, que sí las tiene.',
        },
        publish: {
          heading: 'Publicar el {{kind}}',
          button: 'Publicar el {{kind}}',
          ready: 'El borrador guardado del {{kind}} se puede publicar.',
          reasons: {
            unsaved: 'Guarda los cambios antes de publicar.',
            noDraft: 'No hay un borrador guardado del {{kind}} que publicar.',
            noContact:
              'Para publicar, captura el contacto de datos personales y guarda: sin él no se publica ningún aviso.',
            variables:
              'Para publicar, escribe tu texto en lugar de las variables que todavía no se pueden llenar: {{names}}.',
            sections: 'Para publicar, completa las secciones del art. 15 que faltan.',
          },
          first: {
            Full: 'Es la primera versión del aviso integral: cuenta como cambio sustancial.',
            Simplified:
              'Es la primera versión del aviso simplificado: todas las personas de la razón social lo verán antes de su siguiente registro.',
          },
          question: '¿Es un cambio sustancial?',
          questionHelp: {
            Full: 'Queda registrado con la versión. Las personas vuelven a ver el aviso antes de registrar cuando se publica una versión sustancial del simplificado, que remite a este.',
            Simplified:
              'Si lo es, todas las personas de la razón social tendrán que verlo de nuevo antes de su siguiente registro.',
          },
          yes: 'Sí, es un cambio sustancial',
          no: 'No, es un cambio menor',
          answerError: 'Indica si el cambio es sustancial.',
          confirm: 'Publicar la versión {{number}} del {{kind}}',
          cancel: 'Cancelar',
          published: {
            FullSubstantial:
              'Publicaste la versión {{number}} del aviso integral como cambio sustancial.',
            FullMinor: 'Publicaste la versión {{number}} del aviso integral como cambio menor.',
            SimplifiedSubstantial:
              'Publicaste la versión {{number}} del aviso simplificado. Todas las personas de la razón social lo verán antes de su siguiente registro.',
            SimplifiedMinor:
              'Publicaste la versión {{number}} del aviso simplificado como cambio menor: quien vio la versión anterior no tiene que verlo de nuevo.',
          },
        },
        failures: {
          changed:
            'Otra persona cambió el aviso mientras lo editabas, y no se guardó nada. Tus cambios siguen en el editor: carga lo guardado y vuelve a guardar sobre esa versión, o descarta tus cambios.',
          reload: 'Cargar lo guardado',
          reloadFailed:
            'No se pudo cargar lo guardado. Tus cambios siguen en el editor; vuelve a intentarlo.',
          noContact:
            'No se publicó: falta el contacto de datos personales, y sin él no se publica ningún aviso. Captúralo y guarda.',
          sections:
            'El aviso integral que se publicaría no tiene todas las secciones del art. 15. Revisa la lista.',
          variables:
            'El borrador usa variables que todavía no se pueden llenar. Escribe ese texto directamente y guarda.',
          noDraft:
            'Ya no hay un borrador del {{kind}} que publicar; quizá otra persona lo publicó. Revisa las versiones.',
        },
        preview: {
          frame: 'Vista previa del {{kind}} en un celular',
        },
      },
      versions: {
        caption: 'Las versiones publicadas de los dos avisos, de la más reciente a la más antigua',
        kind: 'Aviso',
        viewVersion: 'Ver el texto de la versión {{number}} del {{kind}}',
      },
      version: {
        title: 'Versión {{number}} del {{kind}}',
        sections: 'Secciones del art. 15',
        sha: 'Huella SHA-256 del texto',
        text: 'Texto publicado',
        frame: 'Texto de la versión {{number}} del {{kind}} en un celular',
        back: 'Volver al aviso de privacidad',
        notFound: 'Esa versión del aviso de privacidad no existe.',
      },
    },
    // UX-002 in the portal of the worker (`[WT]`; RF-ADM-014, PRV-005, PRV-007, PRV-036; BLK-F1-020 part 20j-1): the simplified privacy notice of the
    // employer, which the worker sees before any capture in the web and records as seen with "Entendido". Not an acceptance (08 S-04): no checkbox.
    myPrivacyNotice: {
      title: 'Cómo usamos tus datos',
      newVersion: 'Versión nueva',
      newVersionBody:
        'Tu empresa actualizó su aviso de privacidad desde la última vez que lo viste.',
      intro: 'Antes de registrar tu jornada, lee cómo usa tus datos tu empresa.',
      // The microcopy of 09 UX-002.
      responsible:
        'Tu empresa es responsable de tus datos. Jornada solo los guarda por encargo de tu empresa. Nunca rastreamos tu ubicación durante el día.',
      notice: 'Aviso de privacidad simplificado',
      contact: 'Para ejercer tus derechos sobre tus datos: {{contact}}',
      readFull: 'Leer aviso de privacidad completo',
      noFull: 'Tu empresa todavía no publica su aviso de privacidad integral.',
      version: 'Versión {{number}}, publicada el {{date}}.',
      notConsent:
        'Con «Entendido» solo queda constancia de que viste esta versión: tu registro de jornada no depende de tu consentimiento.',
      submit: 'Entendido',
      done: 'Listo. Ya puedes registrar tu jornada.',
      changed:
        'Tu empresa publicó otra versión del aviso mientras lo leías, y no se registró nada. Esta es la versión vigente: léela y selecciona «Entendido».',
      failedTitle: 'No se registró',
      failed:
        'No pudimos registrar que viste el aviso. Revisa tu conexión e inténtalo de nuevo con «Entendido».',
      // 09 UX-002, "Estados": the web keeps no copy of the notice, so without the API there is no notice to show and no punch.
      loadFailedTitle: 'Necesitas conexión para continuar',
      loadFailed:
        'Antes de registrar tu jornada debes ver el aviso de privacidad de tu empresa, y no pudimos cargarlo. Revisa tu conexión e inténtalo de nuevo.',
    },
    // UX-003 in the portal of the worker (`[WT]`; RF-ADM-013, PRV-034, NRM-014/015, D15, RN-189; BLK-F1-020 part 20j-2): the agreement of the employer,
    // next to the punch panel and never instead of it (D15), accepted only after reading it to the end, with the exact version and its hash.
    myAgreement: {
      title: 'Convenio de registro de jornada',
      subtitle: 'El acuerdo sobre cómo se registra tu jornada',
      // 09 UX-003, "Estados": the header of a new version.
      updated: 'Tu empresa actualizó el convenio',
      updatedBody:
        'Aceptaste la versión {{accepted}}; esta es la versión {{number}}. Mientras no la aceptes, tus registros siguen ligados a la que aceptaste.',
      previous: 'Descargar la versión {{number}} que aceptaste (archivo de texto)',
      reviewTitle: 'Versión {{number}} por aceptar',
      text: 'Texto del convenio, versión {{number}}',
      version: 'Versión {{number}}, publicada el {{date}}.',
      download: 'Descargar el convenio (versión {{number}}, archivo de texto)',
      // The microcopy of 09 UX-003.
      noBlock:
        'Si no lo aceptas, puedes seguir registrando tu jornada. Tu empresa verá que está pendiente.',
      keep: 'Puedes descargar lo que aceptaste cuando quieras en Mis documentos.',
      // 09 UX-003, "A11y": why "Acepto el convenio" is disabled.
      readFirst: 'Lee el convenio hasta el final para poder aceptarlo',
      accept: 'Acepto el convenio',
      later: 'Ahora no',
      // 09 UX-003, "Acciones": "Aceptaste el convenio v3 el 13/11/2026 10:21".
      accepted: 'Aceptaste el convenio v{{number}} el {{date}} {{time}}',
      toDocuments: 'Ver lo que aceptaste en Mis documentos',
      // What stays in "Mi jornada" after "Ahora no", or for a version the person declined elsewhere (UX-010: the banner "convenio pendiente").
      postponed:
        'El convenio de registro de jornada sigue pendiente. Puedes seguir registrando tu jornada y aceptarlo cuando quieras, aquí o en Mis documentos.',
      review: 'Revisar y aceptar',
      changed:
        'Tu empresa publicó otra versión del convenio mientras lo leías, y no se registró nada. Esta es la versión vigente: léela hasta el final para aceptarla.',
      failedTitle: 'No se registró tu aceptación',
      failed:
        'No pudimos registrar que aceptaste el convenio. Inténtalo de nuevo con «Acepto el convenio».',
      // 09 UX-003, "Estados", without a connection.
      offline: 'Para aceptar necesitas conexión. Puedes hacerlo después desde Mis documentos.',
      loadFailed:
        'No pudimos cargar tu convenio de registro de jornada. Puedes seguir registrando tu jornada y consultarlo después en Mis documentos.',
    },
    // UX-042 in the portal of the worker (`/mi/documentos`, 09 §3.2; BLK-F1-020 parts 20j-1 and 20j-2): the agreement (the version accepted, its download
    // and "Revisar y aceptar") and the privacy notice (the version in force, the one the person saw and the way to read it again).
    myDocuments: {
      title: 'Mis documentos',
      noRelation:
        'No tienes una relación laboral vigente, así que no hay documentos de tu empresa que consultar.',
      agreement: {
        title: 'Convenio de registro',
        none: 'Tu empresa todavía no publica su convenio de registro de jornada.',
        status: 'Estado',
        statuses: {
          Accepted: 'Aceptado',
          PendingReacceptance: 'Versión nueva por aceptar',
          Declined: 'Declinaste la versión pendiente',
        },
        accepted: 'Versión aceptada',
        acceptedValue: 'Versión {{number}}, el {{date}} a las {{time}}',
        notAccepted: 'Todavía no has aceptado ninguna versión',
        download: 'Descargar el convenio que aceptaste (versión {{number}}, archivo de texto)',
        pending:
          'Tienes la versión {{number}} por aceptar. Mientras no la aceptes puedes seguir registrando tu jornada.',
        loadFailedTitle: 'No pudimos cargar tu convenio',
      },
      privacy: {
        title: 'Aviso de privacidad',
        none: 'Tu empresa todavía no publica su aviso de privacidad.',
        inForce: 'Versión vigente',
        inForceValue: 'Versión {{number}}, publicada el {{date}}',
        seen: 'Lo viste',
        seenValue: 'Versión {{number}}, el {{date}}',
        notSeen: 'Todavía no lo has visto',
        pending: 'Verás la versión vigente antes de tu siguiente registro.',
        contact: 'Contacto para tus datos personales',
        noSimplified: 'Tu empresa todavía no publica su aviso de privacidad simplificado.',
      },
    },
    // The full privacy notice in force of the employer of the worker (art. 15 LFPDPPP; "Leer aviso completo" of 09 UX-002), as text: the PDF arrives later.
    myFullPrivacyNotice: {
      title: 'Aviso de privacidad integral',
      version: 'Versión {{number}}, publicada el {{date}}.',
      none: 'Tu empresa todavía no publica su aviso de privacidad integral.',
      text: 'Texto del aviso de privacidad integral',
      download: 'Descargar el aviso de privacidad integral (archivo de texto)',
      backToDay: 'Volver a Mi jornada',
      backToDocuments: 'Volver a Mis documentos',
    },
    // UX-040, the tab Bandeja (`/mi/notificaciones`, 09 §3.2; RF-NOT-002; BLK-F1-021 part 21d): every person of a tenant over their own notifications.
    // The empty state is the one of UX-040; the filter by read mark is RF-NOT-002's "Leídas y no leídas". The tab Preferencias is of BLK-F2-007.
    notifications: {
      title: 'Notificaciones',
      intro:
        'Los avisos de los últimos 90 días, del más reciente al más antiguo. Al abrir uno, lo marcamos como leído y te llevamos a su pantalla.',
      filter: {
        label: 'Mostrar',
        all: 'Todas',
        unread: 'Sin leer',
        read: 'Leídas',
      },
      list: {
        label: 'Tus notificaciones, de la más reciente a la más antigua',
        unread: 'Sin leer',
        more: 'Cargar más notificaciones',
      },
      // When a notification arrived (UX-040: "hora relativa"), by the clock of the server; from a week on, its date.
      time: {
        now: 'Hace un momento',
        minutes: 'Hace {{count}} min',
        hours: 'Hace {{count}} h',
        days: 'Hace {{count}} día',
        days_other: 'Hace {{count}} días',
        date: 'El {{date}}',
      },
      zone: 'Las fechas son de la Ciudad de México.',
      markAll: {
        action: 'Marcar todo como leído',
        done: 'Listo: marcamos todas tus notificaciones como leídas.',
        failed: 'No pudimos marcar tus notificaciones como leídas. Intenta de nuevo.',
      },
      open: {
        failed: 'No pudimos abrir la notificación. Intenta de nuevo.',
        gone: 'Esa notificación ya no está disponible. Actualizamos la lista.',
        noRoute:
          'No podemos abrir la pantalla de esta notificación desde aquí. La dejamos sin leer para que no se te pase.',
      },
      empty: {
        title: 'No tienes notificaciones.',
        body: 'Aquí verás los avisos sobre tu registro, tus correcciones y tus documentos.',
        unreadTitle: 'No tienes notificaciones sin leer.',
        unreadBody: 'Elige «Todas» en «Mostrar» para ver las que ya leíste.',
        readTitle: 'No tienes notificaciones leídas.',
        readBody: 'Cuando abras una notificación, aparecerá aquí.',
      },
    },
    // The workdays (BLK-F1-022 part 22b): the history of the worker (`/mi/historial`, the minimum of UX-020 that leads to a day), the detail of a day
    // (UX-021), the workdays of a worker for a manager and HR by week and by day (UX-055) and `WorkdayTimeline` (09 §2.4). With the vocabulary for the
    // worker (09 §2.5: "registro", never "marcaje"). An estimated time always says so in words (RN-007, D50: `time.estimated`).
    workdays: {
      // 09 §2.5 "Sesión vencida" (the pattern of BLK-F1-022 part 22e-1): a read of a workday or a list that answers 401 says so, and nothing is read again.
      session: {
        title: 'Tu sesión terminó',
        body: 'Vuelve a entrar para continuar.',
        action: 'Volver a entrar',
      },
      history: {
        intro:
          'Tus jornadas calculadas por semana o por mes. Abre un día para ver cada registro, sus correcciones y tus notas.',
        caption: 'Tus jornadas de {{period}}, del primer día al último',
        weekCaption: 'Tus jornadas de la semana del {{from}} al {{to}}, del primer día al último',
        empty: {
          title: 'No hay jornadas calculadas en este mes.',
          body: 'Cuando registres tu entrada y tu salida, tu jornada aparecerá aquí.',
        },
        weekEmpty: {
          title: 'No hay jornadas calculadas en esta semana.',
          body: 'Cuando registres tu entrada y tu salida, tu jornada aparecerá aquí.',
        },
        back: 'Volver a Mi historial',
        // UX-020 item 1: the segmented "Semana | Mes" (BLK-F1-027 part 27g-1).
        modes: {
          label: 'Ver tu historial por',
          week: 'Semana',
          month: 'Mes',
        },
        loaded: {
          week: '{{count}} jornada calculada en esta semana.',
          week_other: '{{count}} jornadas calculadas en esta semana.',
          month: '{{count}} jornada calculada en este mes.',
          month_other: '{{count}} jornadas calculadas en este mes.',
        },
        weekStartLoading: 'Consultando en qué día empieza la semana en tu empresa…',
        weekStartFailed: 'No pudimos saber en qué día empieza la semana en tu empresa.',
        // UX-020 item 3: the summary of the period (07 GET /me/summary; part 27b-2). D63: a day without a record is "Sin registro", never an absence.
        summary: {
          week: 'Resumen de la semana',
          month: 'Resumen del mes',
          worked: '{{worked}} de {{scheduled}} programadas',
          workedOnly: '{{worked}} trabajadas',
          none: 'Todavía no hay días que resumir en este periodo.',
          difference: 'Diferencia con lo programado',
          withoutRecord: 'Días sin registro',
          underReview: 'Días en revisión',
          corrected: 'Días corregidos',
          disputed: 'Días en disputa',
          incomplete: 'Días incompletos',
          lates: 'Retardos',
          latesNotified: '{{lates}} ({{notified}} avisados)',
          overtime: 'Tiempo extra registrado',
          notYet: {
            lates: 'Aún no se calculan',
            overtime: 'Aún no se registra',
          },
          unavailable: 'Sin dato',
          provisional: 'De lo trabajado, {{duration}} está en revisión: puede cambiar.',
          disputedHours: 'De lo trabajado, {{duration}} está en disputa.',
          notices: 'Avisos del resumen',
          // The legend of D54 (DD-2) that 07 sends in `notices`: what the summary cannot tell yet. One this web does not know yet is left out.
          notice: {
            AuthorizedAbsencesNotRecorded:
              'Las ausencias autorizadas (vacaciones, permisos, incapacidades) aún no se registran aquí: un día programado sin registros cuenta como «Sin registro».',
            AuthorizedOvertimeNotRecorded:
              'Las horas extra autorizadas aún no se registran: la diferencia es lo trabajado menos lo programado y no son horas extra.',
          },
          dataAsOf: 'Cifras al {{date}} a las {{time}}.',
        },
        // UX-020 item 5: the month as a calendar, an icon per day with its legend, and its alternative list (A11y of UX-020, 09 §8).
        calendar: {
          caption: 'Calendario de {{period}}',
          asList: 'Ver como lista',
          asCalendar: 'Ver como calendario',
          shownList: 'Ahora ves la lista de días.',
          shownCalendar: 'Ahora ves el calendario.',
          legend: 'Leyenda del calendario',
          // The visible number of a day is a word of its name (WCAG 2.5.3, «Label in Name»): "Jueves 10 de diciembre de 2026", never "10/12/2026".
          date: '{{weekday}} {{number}} de {{month}}',
          day: '{{day}}: {{state}}',
          weekdays: {
            Mon: 'Lun',
            Tue: 'Mar',
            Wed: 'Mié',
            Thu: 'Jue',
            Fri: 'Vie',
            Sat: 'Sáb',
            Sun: 'Dom',
          },
          marks: {
            dispute: 'En disputa',
            incomplete: 'Incompleta',
            review: 'En revisión',
            corrected: 'Corregido',
            open: 'En curso',
            calculated: 'Jornada calculada',
            none: 'Sin jornada calculada',
          },
        },
      },
      mine: {
        title: 'Tu jornada del {{day}}',
        notFound: {
          title: 'No hay una jornada calculada de ese día.',
          body: 'Puede que ese día no tuvieras registros o que tu jornada aún no se calcule.',
        },
        showHistory: 'Ver historial de cambios',
        hideHistory: 'Ocultar historial de cambios',
      },
      employee: {
        title: 'Jornada de un trabajador',
        intro:
          'Sus jornadas calculadas, semana por semana. Abre un día para ver cada registro con sus correcciones y quién las hizo.',
        caption: 'Jornadas de la semana del {{from}} al {{to}}, del primer día al último',
        dayTitle: 'Jornada del {{day}}',
        week: 'Ver la semana',
        empty: {
          title: 'No hay jornadas calculadas en esta semana.',
          body: 'Elige otra semana con las flechas.',
        },
        // 07: a worker out of the scope, of another company or that does not exist, and a date out of the scope, all answer 404, without telling which.
        notFound: {
          title: 'No encontrada o fuera de tu alcance.',
          body: 'La persona o el día no existen, o no están a tu alcance.',
        },
        weekStartFailed: 'No pudimos saber en qué día empieza la semana en tu empresa.',
        loaded: '{{count}} jornada calculada en esta semana.',
        loaded_other: '{{count}} jornadas calculadas en esta semana.',
      },
      // The days of a week or a month, one row each; a date without a calculated workday says so (PA-022-3).
      days: {
        day: 'Día',
        hours: 'Entrada y salida',
        worked: 'Trabajado',
        state: 'Estado',
        dayName: '{{weekday}} {{date}}',
        none: 'Sin jornada calculada',
        range: '{{from}} a {{to}}',
        noEnd: '{{from}} a — (sin salida)',
        noStart: '— a {{to}} (sin entrada)',
        empty: 'Sin registros',
        noFlags: 'Sin marcas',
        // The kind of a day with a calculated workday, as a chip of UX-020 ("Descanso", "Festivo"); a workday on a working day has none.
        dayKinds: {
          RestDay: 'Descanso',
          NonWorkingDay: 'No laborable',
          Holiday: 'Festivo',
        },
        separator: '; ',
        noValue: '—',
      },
      summary: {
        heading: 'Resumen del día',
        headingOf: 'Jornada {{place}} de {{total}}',
        range: 'De {{from}} a {{to}}',
        rangeNextDay: 'De {{from}} a {{to}} del {{day}}',
        noEnd: 'Desde {{from}}, sin salida registrada',
        noStart: 'Hasta {{to}}, sin entrada registrada',
        noPunches: 'Sin registros de entrada ni de salida',
        dayKind: 'Tipo de día',
        dayKinds: {
          Workday: 'Laboral',
          NonWorkingDay: 'No laborable',
          RestDay: 'Descanso',
          Holiday: 'Festivo',
          unknown: 'Otro',
        },
        holiday: '{{kind}}, festivo',
        workMode: 'Modalidad',
        workdayType: 'Tipo de jornada',
        workdayTypeActual: '{{type}} (lo trabajado fue {{actual}})',
        scheduled: 'Programado',
        gross: 'Tiempo bruto',
        breaks: 'Pausas que no cuentan',
        paidBreaks: 'Pausas que cuentan como trabajadas',
        earlyExcluded: 'Llegada anticipada que no cuenta',
        worked: 'Tiempo trabajado',
        provisional: 'De lo trabajado, en revisión',
        disputed: 'De lo trabajado, en disputa',
        night: 'Tiempo nocturno',
        calculatedAt: 'Calculada el {{date}} a las {{time}}.',
        // The flags of RN-031 that have no state of 09 §2.2 (the others are StatusBadge: Incompleta, En revisión, Corregido, En disputa).
        flags: {
          Open: 'En curso',
          PostClose: 'Ajustada después del cierre',
          Exempt: 'Sin control de horario',
        },
        notices: {
          heading: 'Avisos del día',
          missing: {
            ClockIn: 'Falta registrar la entrada.',
            ClockOut: 'Falta registrar la salida.',
            BreakStart: 'Falta registrar el inicio de una pausa.',
            BreakEnd: 'Falta registrar el fin de una pausa.',
            other: 'Falta un registro.',
          },
          outOfSequence: 'Un registro no sigue el orden del día (entrada, pausas y salida).',
          breakNotRecorded: 'No se registró la pausa de {{kind}} del horario ({{minutes}}).',
          breakOverrun: 'La pausa de {{kind}} duró {{over}} más de lo previsto ({{minutes}}).',
          deducted: 'Se descontó la pausa de {{kind}} sin registrarla: {{minutes}}.',
          unknown: 'Otro aviso del cálculo de la jornada.',
        },
      },
      timeline: {
        heading: 'Registros del día',
        caption: 'Registros del día en el orden de su hora vigente',
        asTable: 'Ver como tabla',
        asList: 'Ver como lista',
        shownAsTable: 'Mostramos los registros como tabla.',
        shownAsList: 'Mostramos los registros como lista.',
        empty: 'Este día no tiene registros.',
        folio: 'Folio {{folio}}',
        types: {
          ClockIn: 'Entrada',
          ClockOut: 'Salida',
          BreakStart: 'Inicio de pausa',
          BreakEnd: 'Fin de pausa',
        },
        typeWithBreak: '{{type}} ({{kind}})',
        channels: {
          App: 'Desde la app del celular',
          Kiosk: 'En el kiosco',
          Web: 'Desde la web',
          Correction: 'Agregado por una corrección',
          SupervisorAssisted: 'Con un supervisor',
          unknown: 'Por otro medio',
        },
        // RF-MAR-013 CA1 and UX-021 A11y: both values, the original struck through, said "Original 18:00, reemplazado por 19:00".
        change: {
          original: 'Original:',
          inForce: 'Vigente:',
          said: 'Original {{from}}, reemplazado por {{to}}',
        },
        estimatedNote:
          'Una hora con «(estimada)» no la observó el servidor: se registró sin conexión o se declaró en una corrección. No es una hora certificada.',
        evidence: {
          source: 'Origen de la hora registrada: {{source}}.',
          sources: {
            ServerReceipt: 'la del servidor al recibirlo',
            MonotonicEstimate: 'estimada con el reloj del celular desde su última conexión',
            DeviceClockCorrected: 'la del celular, ajustada con la del servidor',
            Unverifiable: 'no se puede confirmar',
            unknown: 'sin dato',
          },
          capture: 'En la zona donde se registró: {{time}} ({{zone}}).',
        },
        corrections: {
          label: 'Correcciones de este registro',
          others: 'Otras correcciones del día',
          othersHelp: 'Correcciones de este día que no cambian un registro de la lista.',
        },
        correction: {
          kinds: {
            AddPunch: 'Agregar un registro',
            ChangeTime: 'Cambiar la hora',
            ChangeType: 'Cambiar el tipo',
            InvalidatePunch: 'Invalidar el registro',
            ReassignWorkdayDate: 'Pasar el registro a otra jornada',
            unknown: 'Otra corrección',
          },
          proposed: 'Propuesta por {{who}} el {{date}} a las {{time}}',
          requested: 'Solicitada por {{who}} el {{date}} a las {{time}}',
          value: {
            typeAndTime: 'Propone: {{type}} {{time}}',
            time: 'Propone la hora {{time}}',
            type: 'Propone el tipo {{type}}',
            invalidate: 'Propone invalidar el registro',
            date: 'Propone pasarlo a la jornada del {{date}}',
          },
          // RN-187 with the words of 09 §2.5 and F-10, for HR and the manager; `self` is how the worker reads them (UX-021, RN-164).
          status: {
            PendingEmployee: 'Esperando al trabajador',
            PendingApproval: 'En aprobación',
            Accepted: 'Aceptada',
            Rejected: 'No aceptada por el trabajador',
            RejectedRequest: 'Rechazada',
            NoResponse: 'Sin respuesta',
            EmployerResolved: 'Aplicada sin acuerdo del trabajador · en disputa',
            Withdrawn: 'Retirada',
            unknown: 'Otro estado',
          },
          statusSelf: {
            PendingEmployee: 'Esperando tu respuesta',
            Rejected: 'No la aceptaste',
            EmployerResolved: 'Aplicada sin tu acuerdo · en disputa',
          },
          by: 'por {{who}} el {{date}} a las {{time}}',
          due: 'Plazo para responder: hasta el {{date}} a las {{time}}.',
          // The way from the day of the worker to the change (UX-023, BLK-F1-022 part 22d): to answer it, or to read it whole.
          respond: 'Revisar y responder este cambio',
          open: 'Ver este cambio',
          history: 'Historial de la corrección',
          step: '{{event}}: {{who}}, el {{date}} a las {{time}}',
          events: {
            Proposed: 'Propuesta',
            Requested: 'Solicitada',
            ApprovedAsIs: 'Aprobada sin cambios',
            ApprovedWithChanges: 'Aprobada con cambios',
            Accepted: 'Aceptada',
            Rejected: 'Rechazada',
            CounterProposed: 'Contrapropuesta',
            NoResponse: 'Venció el plazo sin respuesta',
            Withdrawn: 'Retirada',
            EmployerResolved: 'Aplicada sin acuerdo (en disputa)',
            unknown: 'Otro paso',
          },
        },
        actor: {
          self: 'ti',
          system: 'el sistema',
          unknown: 'una persona que ya no está en la empresa',
        },
        notes: {
          mine: 'Tu nota',
          theirs: 'Nota del trabajador',
          written: 'Escrita el {{date}} a las {{time}}.',
          removed: 'El texto de esta nota ya se borró al vencer su plazo de conservación.',
        },
        table: {
          time: 'Hora vigente',
          type: 'Tipo',
          original: 'Valor original',
          channel: 'Cómo llegó',
          state: 'Estado',
          folio: 'Folio',
          corrections: 'Correcciones',
          notes: 'Notas',
          unchanged: 'Sin cambios',
          none: 'Ninguna',
          correction: '{{kind}}: {{status}}',
        },
      },
    },
    assistant: {
      title: 'Asistente de configuración',
      intro:
        'Lo mínimo para que tu organización empiece a registrar jornadas. Cada paso se guarda en su pantalla; vuelve aquí cuando quieras para ver lo que falta.',
      ready: 'Listo para operar',
      readyValue: '{{percent}} · {{done}} de {{total}}',
      steps: 'Pasos para operar',
      status: {
        done: 'Listo',
        pending: 'Pendiente',
        loading: 'Revisando…',
        error: 'No se pudo revisar',
      },
      retry: 'Reintentar',
      employer: {
        title: 'Una razón social',
        done: 'Ya hay al menos una razón social activa.',
        pending: 'Da de alta el patrón con su RFC y su domicilio fiscal.',
        add: 'Agregar una razón social',
        see: 'Ver las razones sociales',
      },
      site: {
        title: 'Un centro de trabajo',
        done: 'Ya hay al menos un centro de trabajo activo.',
        pending:
          'Agrega dónde se trabaja, con su zona horaria y las razones sociales que operan ahí.',
        add: 'Agregar un centro de trabajo',
        see: 'Ver los centros de trabajo',
      },
      schedule: {
        title: 'Un horario base',
        done: 'Ya hay al menos una plantilla de horario activa.',
        pending: 'Crea la plantilla de horario que tendrá la mayoría de tus trabajadores.',
        add: 'Crear un horario',
        see: 'Ver los horarios',
      },
      agreement: {
        title: 'El convenio publicado',
        pending: 'Pendiente: convenio',
        body: 'Sin convenio aceptado, el registro pierde fuerza como prueba (art. 132 fr. XXXIV).',
      },
      invite: {
        title: 'Los trabajadores invitados',
        body: 'Todavía no hay invitaciones; mientras, puedes capturar a tus trabajadores en Personas.',
        add: 'Capturar un trabajador',
      },
      // UX-090 "Incluye el control de retención por litigio" (D28; BLK-F1-033 part 33j-3): the way to UX-099, apart from the steps, which it does not
      // count.
      legalHolds: {
        title: 'Retención por litigio',
        body: 'Cuando un juicio, una inspección o una auditoría pidan conservar datos, congela aquí su depuración. No es un paso para operar.',
        link: 'Ir a retención por litigio',
      },
    },
    // UX-099, "Privacidad: ARCO y retención" (09 §3.5, §5.5; BLK-F1-033 part 33j-3): today its tab "Retención por litigio". The tabs "Solicitudes ARCO"
    // (part 33j-2) and "Retención" (BLK-F2-001) add their words here when they arrive.
    privacy: {
      title: 'Privacidad',
      tabs: {
        label: 'Secciones de privacidad',
        legalHolds: 'Retención por litigio',
      },
    },
    // The tab "Retención por litigio" of UX-099 (D28, RF-AUT-008, PRV-025; 07 API-Privacy-Admin): the holds of 06 ENT-LegalHold, which 09 calls
    // "congelamientos", their placement and their release.
    legalHolds: {
      title: 'Retención por litigio',
      intro:
        'Un congelamiento suspende la depuración de las categorías de datos que nombra, de un trabajador, un centro de trabajo, una razón social o toda la organización, mientras dure un juicio, una inspección o una auditoría. Lo que cubre no se borra hasta que se levanta.',
      zone: 'Las fechas y horas son de la Ciudad de México.',
      add: 'Nuevo congelamiento',
      placed:
        'Colocaste el congelamiento del expediente {{caseReference}}. La depuración ya omite lo que cubre.',
      released:
        'Levantaste el congelamiento del expediente {{caseReference}}. La depuración vuelve a aplicar a lo que cubría, según sus plazos.',
      wholeTenant: 'Toda la organización',
      self: 'Tú',
      someone: 'Otra persona de la organización',
      dateTime: '{{date}} a las {{time}}',
      scopes: {
        Employee: 'Trabajador',
        WorkSite: 'Centro de trabajo',
        Employer: 'Razón social',
        Tenant: 'Organización',
      },
      statuses: {
        Active: 'Activo',
        Released: 'Levantado',
      },
      // 06 ENT-RetentionPolicy `DataCategory`, in its order, with what each one holds (`Compliance.Contracts.Retention.DataCategory`).
      categories: {
        TimeRecord: 'Registros de jornada',
        Requests: 'Solicitudes y avisos',
        Location: 'Ubicación de los registros',
        Selfie: 'Fotos de verificación',
        Network: 'Red y navegador',
        RiskSignals: 'Señales de riesgo',
        HealthDocuments: 'Incapacidades y sus comprobantes',
        Audit: 'Bitácora de auditoría',
        Account: 'Cuenta y contacto',
        Notifications: 'Notificaciones',
      },
      categoryHelp: {
        TimeRecord: 'Marcajes, jornadas, correcciones, convenios y consentimientos.',
        Requests: 'Permisos, vacaciones, avisos de retardo y horas extra.',
        Location: 'Las coordenadas precisas de cada registro.',
        Selfie: 'Las fotos tomadas al registrar.',
        Network: 'La dirección IP y el navegador de cada registro.',
        RiskSignals: 'Las señales de riesgo y su revisión humana.',
        HealthDocuments: 'Las incapacidades y sus documentos, sin diagnóstico.',
        Audit: 'Quién hizo qué y cuándo.',
        Account: 'La cuenta de acceso y los datos de contacto.',
        Notifications: 'Los avisos de la app y sus envíos.',
      },
      filters: {
        label: 'Filtrar la lista',
        status: 'Estado',
        scope: 'Alcance',
        any: 'Todos',
        subject: 'Solo los congelamientos de este alcance:',
        clearSubject: 'Ver los de todos',
      },
      list: {
        caption: 'Congelamientos por litigio, del más reciente al más antiguo',
        scope: 'Alcance',
        caseReference: 'Expediente y motivo',
        period: 'Periodo de los datos',
        status: 'Estado',
        placed: 'Creado',
        allDays: 'Todos los días',
        since: 'Desde el {{from}}',
        until: 'Hasta el {{to}}',
        between: 'Del {{from}} al {{to}}',
        unknownName: 'Nombre no disponible',
        choose: 'Elige un congelamiento de la lista para ver su detalle.',
        more: 'Cargar más',
      },
      empty: {
        title: 'Todavía no hay congelamientos',
        body: 'Coloca uno cuando un juicio, una inspección o una auditoría pidan conservar datos que de otro modo se depurarían.',
      },
      emptyFiltered: {
        title: 'Ningún congelamiento coincide con los filtros',
        body: 'Cambia o quita los filtros para ver otros.',
      },
      subjectNotFound: {
        title: 'No encontramos ese alcance',
        body: 'Ese trabajador, centro de trabajo o razón social no existe en tu organización o no está en tu alcance.',
      },
      detail: {
        title: 'Congelamiento del expediente {{caseReference}}',
        scope: 'Alcance',
        categories: 'Categorías congeladas',
        period: 'Periodo de los datos',
        caseReference: 'Expediente',
        reason: 'Motivo',
        status: 'Estado',
        placedAt: 'Creado',
        placedBy: 'Creado por',
        releasedAt: 'Levantado',
        releasedBy: 'Levantado por',
        releaseReason: 'Motivo del levantamiento',
        id: 'Identificador',
        onlySubject: 'Ver solo los congelamientos de este alcance',
        release: 'Levantar',
        close: 'Cerrar el detalle',
      },
      release: {
        title: 'Levantar el congelamiento del expediente {{caseReference}}',
        body: 'Al levantarlo, la depuración vuelve a aplicar a lo que cubría, según sus plazos. El congelamiento sigue en la lista como levantado, y la bitácora guarda quién lo levantó y cuándo.',
        reason: 'Motivo del levantamiento',
        reasonHelp: 'Obligatorio, hasta 400 caracteres.',
        reasonError: 'Escribe el motivo, de hasta 400 caracteres.',
        confirm: 'Levantar congelamiento',
        cancel: 'Cancelar',
        changed:
          'El congelamiento cambió desde que lo leíste, así que no se levantó. Volvimos a leer la lista: revísalo y vuelve a intentarlo.',
        released:
          'No se levantó: el congelamiento ya no está activo, o se colocó hace un instante según el reloj del servidor. Volvimos a leer la lista; si sigue activo, vuelve a intentarlo.',
        notFound:
          'Ese congelamiento ya no existe o no está en tu alcance. Volvimos a leer la lista.',
        busy: 'Otra operación de retención de tu organización está en curso, así que no se levantó. Intenta de nuevo en unos momentos.',
        running:
          'Tu solicitud anterior para levantarlo sigue en curso. Espera unos segundos y vuelve a intentarlo.',
        applied:
          'Esta solicitud ya se había aplicado, pero su respuesta no llegó. Volvimos a leer la lista para mostrar cómo quedó.',
        precondition:
          'No pudimos enviar la versión del congelamiento que leíste. Volvimos a leer la lista; vuelve a intentarlo.',
        unreachable:
          'No sabemos si se levantó, porque la respuesta no llegó. Volvimos a leer la lista; si sigue activo, vuelve a intentarlo: la misma solicitud no se aplica dos veces.',
        forbidden: {
          title: 'No puedes levantar congelamientos',
          body: 'Levantar un congelamiento es del administrador de la organización.',
        },
      },
      form: {
        title: 'Nuevo congelamiento',
        intro:
          'Congela la depuración de las categorías de datos que elijas, para un alcance y, si quieres, solo para los datos de un periodo. El expediente y el motivo quedan en el congelamiento; la bitácora guarda solo su huella.',
        scope: 'Alcance',
        scopes: {
          Employee: 'Un trabajador',
          WorkSite: 'Un centro de trabajo',
          Employer: 'Una razón social',
          Tenant: 'Toda la organización',
        },
        workSite: 'Centro de trabajo',
        workSitePlaceholder: 'Elige un centro',
        inactiveSite: '{{name}} (inactivo)',
        employer: 'Razón social',
        employerPlaceholder: 'Elige una razón social',
        inactiveEmployer: '{{name}} (inactiva)',
        search: 'Buscar trabajador',
        searchHelp:
          'Escribe su nombre o su número de empleado. Aparecen también quienes ya causaron baja.',
        results: 'Trabajadores encontrados',
        noResults: 'Nadie coincide con la búsqueda.',
        employee: '{{name}} (núm. {{number}})',
        terminated: '{{label}}, con baja',
        subjectError: 'Elige a quién o a qué cubre el congelamiento.',
        categories: 'Categorías de datos que se congelan',
        categoriesHelp: 'Elige al menos una: solo esas dejan de depurarse.',
        categoriesError:
          'Elige al menos una categoría: un congelamiento sin categorías no congela nada.',
        periodFrom: 'Primer día de los datos',
        periodTo: 'Último día de los datos',
        periodHelp: 'Opcional. Sin fechas, cubre los datos de todos los días.',
        periodFromError: 'Escribe una fecha válida o déjala vacía.',
        periodToError: 'Escribe una fecha válida, no anterior al primer día, o déjala vacía.',
        caseReference: 'Expediente',
        caseReferenceHelp:
          'El número del juicio o de la inspección, o la referencia del caso. Hasta 120 caracteres.',
        caseReferenceError: 'Escribe el expediente, de hasta 120 caracteres.',
        reason: 'Motivo',
        reasonHelp: 'Por qué se congela. Hasta 400 caracteres.',
        reasonError: 'Escribe el motivo, de hasta 400 caracteres.',
        submit: 'Colocar congelamiento',
        cancel: 'Cancelar',
        subjectNotFound:
          'No encontramos ese trabajador, centro de trabajo, razón social u organización en tu alcance, así que no se colocó. Colocar un congelamiento pide alcanzar toda la organización: hoy lo hace el administrador.',
        busy: 'Otra operación de retención de tu organización está en curso, así que no se colocó. Intenta de nuevo en unos momentos.',
        running:
          'Tu solicitud anterior para colocarlo sigue en curso. Espera unos segundos y vuelve a intentarlo.',
        applied:
          'Este congelamiento ya se había colocado, pero su respuesta no llegó. Revisa los congelamientos de su alcance.',
        appliedLink: 'Ver los congelamientos de este alcance',
        precondition: 'No pudimos enviar la clave de la operación. Vuelve a intentarlo.',
        unreachable:
          'No sabemos si se colocó, porque la respuesta no llegó. Vuelve a intentarlo: la misma solicitud no se coloca dos veces.',
        forbidden: {
          title: 'No puedes colocar congelamientos',
          body: 'Colocar un congelamiento es del administrador de la organización, o de RH con una concesión explícita.',
        },
      },
      // 05 §8.3, 07 §2.2: placing or releasing a hold asks for a recent authentication; the sign-in comes back here.
      reauth: {
        title: 'Confirma tu identidad',
        body: 'Colocar o levantar un congelamiento pide que hayas iniciado sesión hace poco. Confirma tu identidad y vuelve a esta página.',
        expired:
          'Tu confirmación de identidad venció antes de guardar, así que no se cambió nada. Confírmala de nuevo y vuelve a intentarlo.',
      },
    },
    // UX-075, the export for the authority (09 §5.4, F-19; BLK-F1-029 part 29j-1): a wizard of 4 steps over POST /exports/authority. The reasons are
    // those of RF-AUT-005 by the exact name the API reads (ExportReasonCode).
    authority: {
      title: 'Exportación para la autoridad',
      intro:
        'Genera el registro electrónico de jornada que pide una inspección o un juicio. Se arma en segundo plano y te avisamos cuando esté listo.',
      downloads: 'Las exportaciones que ya pediste están en el centro de descargas.',
      downloadsLink: 'Ir al centro de descargas',
      auditLog: 'Quién pidió, descargó o canceló cada exportación queda en la bitácora.',
      auditLogLink: 'Ir a la bitácora',
      steps: {
        label: 'Pasos de la exportación',
        heading: 'Paso {{current}} de {{total}}: {{name}}',
        done: 'completado',
        scope: 'Alcance',
        content: 'Contenido',
        reason: 'Motivo',
        summary: 'Resumen',
      },
      back: 'Anterior',
      next: 'Siguiente',
      submit: 'Generar exportación',
      scope: {
        intro: 'Elige la razón social y el periodo. Los centros y los trabajadores son opcionales.',
        employer: 'Razón social',
        employerPlaceholder: 'Elige una razón social',
        employerInactive: '{{name}} (inactiva)',
        employerError: 'Elige la razón social.',
        noEmployers:
          'Todavía no hay razones sociales. Quien administra tu organización las da de alta en Configuración.',
        workSites: 'Centros de trabajo',
        workSitesHelp:
          'Opcional. Sin elegir ninguno, entran todos los centros de la razón social. Aquí aparecen los centros donde opera hoy.',
        workSitesFirst: 'Elige primero la razón social para ver sus centros.',
        workSitesNone:
          'La razón social no opera hoy en ningún centro. La exportación cubre todos sus centros en el periodo.',
        workSiteInactive: '{{name}} (inactivo)',
        workSitesTooMany:
          'Puedes elegir hasta {{max}} centros. Para más, no elijas ninguno y entran todos.',
        period: 'Periodo',
        from: 'Fecha inicial',
        to: 'Fecha final',
        toHelp: 'El periodo termina hoy a más tardar: {{today}}, hora de la Ciudad de México.',
        fromError: 'Escribe la fecha inicial.',
        toError: 'Escribe la fecha final.',
        toBeforeFrom: 'La fecha final no puede ser anterior a la inicial.',
        toAfterToday: 'El periodo termina hoy a más tardar.',
      },
      workers: {
        legend: 'Trabajadores',
        help: 'Opcional. Sin elegir a nadie, entran todos los adscritos en el periodo, también los dados de baja.',
        everyone:
          'Entran todos los trabajadores adscritos en el periodo, también los dados de baja.',
        search: 'Buscar trabajador',
        searchHelp:
          'El inicio de un nombre o apellido, o el número de empleado completo. Encuentra también a quienes ya se dieron de baja.',
        results: 'Resultados de la búsqueda',
        noResults: 'Nadie coincide con esa búsqueda.',
        employee: '{{name}} · núm. {{number}}',
        terminated: 'Baja',
        add: 'Agregar',
        addLabel: 'Agregar a {{name}}',
        chosen: 'Elegidos: {{count}}',
        remove: 'Quitar',
        removeLabel: 'Quitar a {{name}}',
        tooMany:
          'Puedes elegir hasta {{max}} trabajadores. Para más, no elijas a nadie y elige los centros.',
      },
      content: {
        intro: 'Elige con qué formato se genera y si incluye datos sensibles.',
        template: 'Plantilla de formato',
        templateCurrent: 'La vigente hoy',
        templateHelp:
          'La exportación se genera con la plantilla de formato vigente hoy en el catálogo normativo.',
        sensitive: 'Datos sensibles',
        sensitiveHelp:
          'Por omisión la exportación no incluye coordenadas exactas ni fotos. Inclúyelas solo si la autoridad las pide.',
        coordinates: 'Incluir coordenadas exactas',
        selfies: 'Incluir fotos',
        justification: 'Por qué las incluyes',
        justificationHelp: 'Queda en la bitácora con la solicitud. Hasta {{max}} caracteres.',
        justificationError:
          'Escribe por qué incluyes coordenadas exactas o fotos; queda en la bitácora.',
        justificationTooLong: 'La justificación tiene a lo más {{max}} caracteres.',
      },
      reason: {
        intro:
          'Toda exportación para la autoridad lleva su motivo y su referencia. Quedan en la bitácora.',
        reason: 'Motivo',
        reasonError: 'Elige el motivo de la exportación.',
        reasons: {
          Inspection: 'Inspección',
          Lawsuit: 'Juicio',
          InternalAudit: 'Auditoría interna',
          EmployeeRequest: 'Solicitud del trabajador',
          Other: 'Otro',
        },
        reference: 'Referencia',
        referenceHelp:
          'El número de expediente o de la orden de inspección. Hasta {{max}} caracteres.',
        referenceError:
          'Escribe la referencia: el número de expediente o de la orden de inspección.',
        referenceTooLong: 'La referencia tiene a lo más {{max}} caracteres.',
      },
      summary: {
        intro: 'Revisa la solicitud antes de generarla.',
        employer: 'Razón social',
        workSites: 'Centros de trabajo',
        allWorkSites: 'Todos los de la razón social',
        workers: 'Trabajadores',
        allWorkers: 'Todos los adscritos en el periodo, también los dados de baja',
        period: 'Periodo',
        periodValue: 'Del {{from}} al {{to}}',
        template: 'Plantilla de formato',
        sensitive: 'Datos sensibles',
        noSensitive: 'Sin coordenadas exactas ni fotos',
        coordinates: 'Coordenadas exactas',
        selfies: 'Fotos',
        justification: 'Justificación',
        reason: 'Motivo',
        reference: 'Referencia',
        changeScope: 'Cambiar el alcance',
        changeContent: 'Cambiar el contenido',
        changeReason: 'Cambiar el motivo',
        unknownName: 'Nombre no disponible',
      },
      done: {
        title: 'Pedimos tu exportación',
        body: 'Te avisaremos cuando esté lista; puedes cerrar esta ventana.',
        folio: 'Folio de la solicitud',
        status: 'Estado',
        again: 'Pedir otra exportación',
        downloads: 'Seguirla en el centro de descargas',
      },
      // 05 §8.3, 07 API-Exports ("reauth"): asking for the export needs a recent authentication; the sign-in comes back here.
      reauth: {
        title: 'Confirma tu identidad',
        body: 'Pedir una exportación para la autoridad pide que hayas iniciado sesión hace poco. Confirma tu identidad y vuelve a esta página.',
        expired:
          'Tu confirmación de identidad venció antes de generar la exportación, así que no se pidió nada. Confírmala de nuevo y vuelve a llenar la solicitud.',
      },
      failure: {
        forbidden: {
          title: 'Fuera de tu alcance',
          body: 'Tu alcance no cubre todo lo que pides. Elige centros o trabajadores que alcanzas, o pide la exportación a quien alcanza la razón social.',
        },
        notFound: {
          title: 'No encontramos parte del alcance',
          body: 'La razón social, uno de los centros o uno de los trabajadores ya no está disponible para ti. Revisa el alcance.',
        },
        rateLimited: {
          title: 'Llegaste al límite de exportaciones',
          body: 'Tu organización pidió muchas exportaciones en la última hora o ya tiene varias en curso. No se pidió nada: espera unos minutos y vuelve a intentarlo.',
        },
        conflict: {
          title: 'Esta solicitud ya está en camino',
          body: 'La enviaste hace un momento y todavía se procesa. Espera unos segundos y vuelve a intentarlo: no se pide dos veces.',
        },
        applied: {
          title: 'Tu exportación quizá ya quedó pedida',
          body: 'Recibimos esta solicitud, pero no pudimos mostrarte su folio. Búscala en el centro de descargas antes de pedirla otra vez: si la pides de nuevo con otros datos, sería otra exportación.',
          link: 'Ir al centro de descargas',
        },
        offline: {
          title: 'Sin conexión',
          body: 'No sabemos si la solicitud llegó. Vuelve a intentarlo cuando tengas conexión: si ya había llegado, no se pide dos veces.',
        },
        backToScope: 'Revisar el alcance',
      },
    },
    // UX-113, the downloads center (09 §5.6; BLK-F1-029 part 29j-2): the exports the person asked for (all of the tenant for its administrator), their
    // status, until when their files live, and the download of each file with a link of 24 hours at most (D39).
    downloads: {
      title: 'Centro de descargas',
      intro:
        'Los archivos que se generan en segundo plano. Cada archivo se conserva 7 días, y su enlace de descarga sirve hasta 24 horas: mientras el archivo exista puedes generar uno nuevo.',
      refresh: 'Actualizar',
      autoRefresh:
        'Mientras alguna exportación esté en cola o generándose, la lista se actualiza sola cada 30 segundos.',
      // Day and time of an instant, in the time of Mexico City.
      dateTime: '{{date}} a las {{time}}',
      zone: 'Las fechas y horas son de la Ciudad de México.',
      filters: {
        label: 'Filtrar las exportaciones',
        kind: 'Tipo',
        status: 'Estado',
        all: 'Todos',
      },
      empty: {
        title: 'Sin archivos todavía',
        body: 'Aquí aparecerán los archivos que generes.',
        action: 'Pedir una exportación para la autoridad',
        filteredTitle: 'Ninguna exportación coincide con los filtros',
        filteredBody: 'Cambia el tipo o el estado para ver otras.',
      },
      list: {
        caption: 'Exportaciones, de la más reciente a la más antigua',
        export: 'Exportación',
        requestedBy: 'Pedida por',
        status: 'Estado',
        folio: 'Folio',
        actions: 'Acciones',
        period: 'Del {{from}} al {{to}}',
        report: '{{kind}} {{code}}',
        self: 'Tú',
        unknownRequester: 'Alguien que ya no está en tu organización',
        availableUntil: 'Archivo disponible hasta el {{date}} a las {{time}}',
        details: 'Ver detalle',
        detailsLabel: 'Ver detalle de la exportación pedida el {{date}} a las {{time}}',
        cancel: 'Cancelar',
        cancelLabel: 'Cancelar la exportación pedida el {{date}} a las {{time}}',
        copyFolio: 'Copiar el folio de la exportación pedida el {{date}} a las {{time}}',
        packageHash: 'Hash del paquete',
        copyHash: 'Copiar el hash del paquete de la exportación pedida el {{date}} a las {{time}}',
        // A report has no folio, signed manifest nor verification code (BLK-F1-032 part 32i-2): only the SHA-256 of its file, on its page.
        noFolio: 'Sin folio',
        more: 'Cargar más',
      },
      copy: {
        action: 'Copiar',
        done: 'Copiado',
        failed: 'No se pudo copiar. Selecciónalo y cópialo a mano.',
      },
      detail: {
        back: 'Volver al centro de descargas',
        folio: 'Folio',
        copyFolio: 'Copiar el folio',
        requestedBy: 'Pedida por',
        requestedAt: 'Pedida el',
        period: 'Periodo',
        reason: 'Motivo',
        reference: 'Referencia',
        sensitive: 'Datos sensibles',
        noSensitive: 'Sin coordenadas exactas ni fotos',
        coordinates: 'Coordenadas exactas',
        selfies: 'Fotos',
        completedAt: 'Generada el',
        cutoff: 'Registros hasta el',
        availableUntil: 'Archivos disponibles hasta el',
        verificationCode: 'Código de verificación',
        copyVerificationCode: 'Copiar el código de verificación',
        packageHash: 'Hash del paquete',
        copyPackageHash: 'Copiar el hash del paquete',
        signingKey: 'Llave de firma',
        // A report in the background (BLK-F1-032 part 32i-2): its id instead of a folio, no signed manifest, and no notice promised while N-29 is not
        // connected (PREGUNTA ABIERTA 9 of the note of 32).
        identifier: 'Identificador',
        copyIdentifier: 'Copiar el identificador',
        reportNote:
          'Un reporte no lleva folio, manifiesto firmado ni código de verificación. Para comprobar el archivo descargado, calcula su SHA-256 y compáralo con el de la lista de archivos.',
        waitingReport:
          'Todavía no tiene archivos. Esta página se actualiza sola mientras se genera; cuando esté listo, lo descargas aquí.',
        failedReasons: {
          ExportAccessRevoked:
            'No se generó: al llegarle su turno, quien lo pidió ya no tenía permiso para exportar este reporte.',
          ExportScopeEmpty:
            'No se generó: al llegarle su turno, el alcance de quien lo pidió ya no incluía a ningún trabajador.',
          ExportReportRefused:
            'No se generó: el reporte ya no admite el periodo o los filtros con los que se pidió. Pídelo otra vez desde Reportes.',
          ExportReportTooLarge:
            'No se generó: pasa de 1,048,575 filas, lo que cabe en una hoja de cálculo. Acota el periodo o los filtros y pídelo otra vez desde Reportes.',
        },
        failedCode: 'Código para soporte: {{code}}.',
        waiting:
          'Todavía no tiene archivos. Te avisaremos cuando esté lista; mientras tanto, esta página se actualiza sola.',
        failed:
          'No se pudo generar esta exportación. Pídela otra vez; si vuelve a fallar, habla con soporte y dales este código: {{code}}.',
        cancelled: 'Esta exportación se canceló antes de generarse.',
        expired:
          'Sus archivos ya no están disponibles: se conservan 7 días. Para descargarla, pide la exportación otra vez.',
        cancel: 'Cancelar la exportación',
        notFound: {
          title: 'No encontramos esa exportación',
          body: 'Puede que no exista o que no tengas acceso a ella.',
        },
      },
      files: {
        title: 'Archivos',
        caption: 'Archivos de la exportación con su tamaño y su SHA-256',
        name: 'Archivo',
        size: 'Tamaño',
        sha256: 'SHA-256',
        actions: 'Acciones',
        none: 'La exportación no tiene archivos.',
        verifyHelp:
          'Para comprobar un archivo descargado, calcula su SHA-256 y compáralo con el de esta lista.',
        copySha: 'Copiar el SHA-256 de {{name}}',
        download: 'Descargar',
        downloadLabel: 'Descargar {{name}}',
        regenerate: 'Generar enlace nuevo',
        regenerateLabel: 'Generar enlace nuevo para descargar {{name}}',
        started:
          'Descargando {{name}}. El enlace sirve hasta el {{date}} a las {{time}}; después, genera uno nuevo.',
        linkExpired: 'El enlace caducó. Genera uno nuevo para descargar {{name}}.',
        fileExpired:
          'El archivo ya no está disponible (se conserva 7 días). Para descargarlo, pide la exportación otra vez.',
        notReady: 'La exportación todavía no tiene archivos para descargar.',
        notFound: 'No encontramos ese archivo en la exportación.',
        // D54, D63: the file of a report is downloaded only while the scope of the person reaches every worker in it; otherwise the API answers 404.
        notFoundReport:
          'No pudimos darte el enlace: el archivo ya no existe, o tu alcance de hoy ya no incluye a todas las personas que contiene. Si lo necesitas, pide el reporte otra vez desde Reportes.',
        offline: 'Sin conexión. Vuelve a intentarlo cuando tengas conexión.',
        unavailable: 'Ya no se puede descargar',
        // The size of a file, in units of 1,024.
        bytes: '{{value}} B',
        kilobytes: '{{value}} KB',
        megabytes: '{{value}} MB',
        gigabytes: '{{value}} GB',
      },
      // 05 §8.3, 07 API-Exports ("reauth para autoridad"): the link of a file of an authority export needs a recent authentication.
      reauth: {
        title: 'Confirma tu identidad',
        body: 'Descargar una exportación para la autoridad pide que hayas iniciado sesión hace poco. Confirma tu identidad y vuelve a esta página.',
        expired:
          'Descargar una exportación para la autoridad pide que hayas iniciado sesión hace poco, así que no se generó ningún enlace. Confirma tu identidad y vuelve a esta página para descargar el archivo.',
      },
      // 07 POST /exports/{exportId}/cancel: only the requester, only while it waits in the queue.
      cancel: {
        title: '¿Cancelar la exportación pedida el {{date}} a las {{time}}?',
        body: 'Solo se cancela mientras espera en la cola, y la cancelación queda en la bitácora.',
        confirm: 'Sí, cancelar la exportación',
        keep: 'No cancelar',
        close: 'Cerrar',
        done: 'Cancelamos la exportación pedida el {{date}} a las {{time}}. Folio: {{folio}}.',
        doneReport: 'Cancelamos el reporte pedido el {{date}} a las {{time}}.',
        conflict:
          'La exportación ya no está en cola: empezó a generarse o terminó, así que no se canceló.',
        notFound:
          'No encontramos la exportación para cancelarla: solo quien la pidió puede cancelarla.',
        offline:
          'Sin conexión. No sabemos si se canceló: vuelve a intentarlo; no se cancela dos veces.',
        running:
          'Tu cancelación anterior todavía se está procesando. Espera unos segundos y vuelve a intentarlo; no se cancela dos veces.',
        applied:
          'Quizá ya se canceló: tu cancelación anterior llegó, pero se perdió su respuesta. Revisa su estado, que acabamos de volver a leer.',
      },
    },
    // UX-076, the audit log and the log of the exports (09 §3.5, F-19; RF-ADM-017, RF-AUT-005, PRV-032; BLK-F1-029 part 29k): read only, without a
    // personal value in clear (07 GET /audit-entries). The actions, the kinds of entity and the fields go by the exact name of the API.
    auditLog: {
      title: 'Bitácora de auditoría y de exportaciones',
      intro:
        'Quién hizo qué, cuándo y sobre qué. La bitácora es de solo lectura: nadie puede cambiarla, y los datos personales aparecen protegidos, nunca en claro.',
      zone: 'Las fechas y horas son de la Ciudad de México.',
      tabs: {
        label: 'Secciones de la bitácora',
        actions: 'Acciones',
        exports: 'Exportaciones',
      },
      assisted: 'Acceso asistido',
      assistedNote:
        'Las acciones que hace soporte en un acceso asistido aparecen marcadas como «Acceso asistido».',
      filters: {
        legend: 'Filtrar las acciones',
        action: 'Acción',
        allActions: 'Todas',
        entityType: 'Tipo de entidad',
        allEntities: 'Todos',
        entityId: 'Id de la entidad',
        entityIdHelp: 'Opcional. El id exacto, como aparece en el detalle de una acción.',
        entityIdInvalid: 'Escribe el id exacto: de 1 a 64 caracteres, sin espacios ni acentos.',
        actor: 'Id de la persona',
        actorHelp: 'Opcional. El id de quien actuó, como aparece en el detalle de una acción.',
        actorInvalid:
          'Escribe el id completo de la persona, como 0190a000-0000-7000-8000-000000000001.',
        from: 'Desde',
        to: 'Hasta',
        datesHelp: 'Opcionales. Días completos, en la hora de la Ciudad de México.',
        dateOutOfRange:
          'Escribe una fecha entre el 01/01/1900 y el 30/12/9998, con año de 4 cifras.',
        toBeforeFrom: 'La fecha final no puede ser anterior a la inicial.',
        sensitiveOnly: 'Solo accesos a datos sensibles',
        sensitiveOnlyHelp:
          'Muestra solo la acción «Acceso a datos sensibles». Mientras esté marcada, no se elige otra acción.',
        apply: 'Aplicar filtros',
        clear: 'Quitar filtros',
      },
      list: {
        heading: 'Resultados',
        caption: 'Acciones de la bitácora, de la más reciente a la más antigua',
        details: 'Detalle',
        when: 'Fecha y hora',
        actor: 'Quién',
        action: 'Acción',
        entity: 'Sobre qué',
        reason: 'Motivo',
        noReason: 'Sin motivo',
        self: 'Tú',
        noRole: 'Sin rol',
        expand: 'Ver el detalle de «{{action}}» del {{date}} a las {{time}}',
        loaded: '{{count}} acción cargada.',
        loaded_other: '{{count}} acciones cargadas.',
        moreAvailable: 'Hay más: usa «Cargar más» para verlas.',
        more: 'Cargar más',
      },
      empty: {
        title: 'Todavía no hay acciones en la bitácora',
        body: 'Aquí aparecerán los cambios de configuración, de personas, de roles y las exportaciones.',
        filteredTitle: 'Ninguna acción coincide con los filtros',
        filteredBody: 'Cambia o quita los filtros para ver otras acciones.',
        notFoundTitle: 'No hay acciones de esa persona o de esa entidad a tu alcance',
        notFoundBody:
          'Revisa el id. Solo aparecen las personas de tu organización y las entidades con acciones que puedes ver.',
      },
      failure: {
        offlineTitle: 'Sin conexión',
        offlineBody: 'No pudimos leer la bitácora. Vuelve a intentarlo cuando tengas conexión.',
        invalidTitle: 'Revisa los filtros',
        invalidBody: 'Alguno de los filtros no tiene el formato esperado. Corrígelo o quítalo.',
      },
      csv: {
        button: 'Exportar CSV',
        help: 'El CSV incluye las acciones cargadas en esta página con los filtros aplicados.',
        helpMore: 'Hay más acciones: cárgalas antes de exportar para incluirlas.',
        done: 'Descargamos el CSV con {{count}} acción.',
        done_other: 'Descargamos el CSV con {{count}} acciones.',
        seq: 'Folio',
        occurredAtLocal: 'Fecha y hora (Ciudad de México)',
        occurredAt: 'Instante (UTC)',
        actorKind: 'Tipo de actor',
        actorId: 'Id de la persona',
        actorRole: 'Rol',
        assisted: 'Acceso asistido',
        supportGrantId: 'Id del acceso asistido',
        action: 'Acción',
        actionCode: 'Código de la acción',
        entity: 'Tipo de entidad',
        entityCode: 'Código del tipo de entidad',
        entityId: 'Id de la entidad',
        reason: 'Motivo',
        changes: 'Cambios (JSON)',
        scope: 'Alcance (JSON)',
        ipCommitment: 'IP protegida (compromiso)',
        prevHash: 'Hash anterior',
        entryHash: 'Hash de la entrada',
      },
      details: {
        seq: 'Folio',
        occurredAt: 'Instante (UTC)',
        actor: 'Quién',
        actorId: 'Id de la persona',
        role: 'Rol',
        supportGrant: 'Id del acceso asistido',
        action: 'Acción',
        entity: 'Sobre qué',
        entityId: 'Id de la entidad',
        reason: 'Motivo',
        ip: 'IP',
        ipProtected: 'Registrada y protegida: la bitácora no la muestra.',
        ipNone: 'Sin IP registrada.',
        entryHash: 'Hash de la entrada',
        byActor: 'Ver solo las acciones de esta persona',
        byEntity: 'Ver solo las acciones sobre esta entidad',
        changes: 'Cambios',
        changesCaption: 'Cambios de la acción, campo por campo',
        field: 'Campo',
        before: 'Antes',
        after: 'Después',
        noChanges: 'La acción no registró cambios de campos.',
        unreadable: 'Los cambios de esta acción solo se pueden ver como JSON.',
        protected: 'Protegido',
        protectedChanged: 'Cambió (dato protegido, no se muestra)',
        protectedUnchanged: 'Sin cambio (dato protegido)',
        scope: 'Alcance',
        noValue: 'Sin valor',
        emptyText: 'Texto vacío',
        emptyList: 'Ninguno',
        yes: 'Sí',
        no: 'No',
        showJson: 'Ver JSON',
        hideJson: 'Ocultar JSON',
        json: 'La acción como la guarda la bitácora, en JSON',
      },
      // The tab "Exportaciones": the exports the API shows to the person (07 GET /exports: their own; all of the tenant to its administrator).
      exports: {
        intro:
          'Las exportaciones que pediste. Si administras tu organización, ves las de todas las personas.',
        allActions:
          'Quién pidió, descargó o canceló cualquier exportación de tu organización está en la pestaña Acciones.',
        allActionsLink: 'Ver las acciones sobre exportaciones',
        caption: 'Exportaciones, de la más reciente a la más antigua',
        reason: 'Motivo',
        expand: 'Ver el detalle de la exportación pedida el {{date}} a las {{time}}',
        empty: {
          title: 'Todavía no hay exportaciones',
          body: 'Aquí aparecerán las exportaciones que se pidan.',
          filteredTitle: 'Ninguna exportación coincide con los filtros',
          filteredBody: 'Cambia el tipo o el estado para ver otras.',
        },
        offlineBody:
          'No pudimos leer las exportaciones. Vuelve a intentarlo cuando tengas conexión.',
        details: {
          reference: 'Referencia',
          sensitive: 'Datos sensibles',
          noSensitive: 'Sin coordenadas exactas ni fotos',
          completedAt: 'Generada el',
          actions: 'Acciones sobre esta exportación',
          actionsCaption: 'Acciones de la bitácora sobre esta exportación',
          file: 'Archivo',
          noFile: '—',
          noActions: 'No hay acciones de esta exportación a tu alcance.',
          more: 'Aquí solo se ven sus {{limit}} acciones más recientes. Hay más, y la solicitud (quién la pidió y por qué) puede estar entre ellas.',
          moreLink: 'Ver todas sus acciones en «Acciones»',
          downloads: 'Abrirla en el centro de descargas',
        },
        loaded: '{{count}} exportación cargada.',
        loaded_other: '{{count}} exportaciones cargadas.',
        csvHelp: 'El CSV incluye las exportaciones cargadas, con quién las pidió por su id.',
        csvHelpMore: 'Hay más exportaciones: cárgalas antes de exportar para incluirlas.',
        csvDone: 'Descargamos el CSV con {{count}} exportación.',
        csvDone_other: 'Descargamos el CSV con {{count}} exportaciones.',
      },
      exportsCsv: {
        folio: 'Folio',
        kind: 'Tipo',
        report: 'Reporte',
        reason: 'Motivo',
        from: 'Desde',
        to: 'Hasta',
        requestedBy: 'Id de quien la pidió',
        requestedAt: 'Pedida el (Ciudad de México)',
        status: 'Estado',
        availableUntil: 'Archivos disponibles hasta (Ciudad de México)',
        verificationCode: 'Código de verificación',
        packageHash: 'Hash del paquete',
      },
      actorKinds: {
        User: 'Persona',
        System: 'Sistema',
        Kiosk: 'Kiosco',
        Support: 'Soporte',
      },
      // A field of a row of history (`assignment.0190…`): its kind and its key.
      fieldWithKey: '{{field}} ({{key}})',
      actionNames: {
        EmployerCreated: 'Razón social dada de alta',
        EmployerUpdated: 'Razón social modificada',
        EmployerDeactivated: 'Razón social desactivada',
        EmployerRegistrationCreated: 'Registro patronal dado de alta',
        EmployerRegistrationDeactivated: 'Registro patronal desactivado',
        WorkSiteCreated: 'Centro de trabajo dado de alta',
        WorkSiteUpdated: 'Centro de trabajo modificado',
        WorkSiteDeactivated: 'Centro de trabajo desactivado',
        DepartmentCreated: 'Área creada',
        DepartmentUpdated: 'Área modificada',
        DepartmentMoved: 'Área movida',
        DepartmentDeactivated: 'Área desactivada',
        TeamCreated: 'Equipo creado',
        TeamUpdated: 'Equipo modificado',
        RoleGranted: 'Rol otorgado',
        RoleRevoked: 'Rol revocado',
        EmployeeCreated: 'Trabajador dado de alta',
        EmployeeUpdated: 'Datos del trabajador modificados',
        EmployeeReassigned: 'Adscripción del trabajador cambiada',
        EmployeeTerminated: 'Baja del trabajador',
        EmployeeRehired: 'Reingreso del trabajador',
        EmployeeTransferred: 'Transferencia del trabajador',
        ManagerAssigned: 'Jefe directo asignado',
        ManagerAssignmentEnded: 'Fin del jefe directo',
        TeamMemberAdded: 'Integrante agregado a un equipo',
        TeamMemberEnded: 'Integrante retirado de un equipo',
        VerificationRuleCreated: 'Regla de verificación creada',
        VerificationRuleUpdated: 'Regla de verificación modificada',
        PolicyGroupCreated: 'Grupo de políticas creado',
        PolicyGroupUpdated: 'Grupo de políticas modificado',
        PolicyGroupMemberAdded: 'Integrante agregado a un grupo de políticas',
        PolicyGroupMemberEnded: 'Integrante retirado de un grupo de políticas',
        PolicyChanged: 'Política cambiada',
        PolicyValueEnded: 'Fin de un valor de política',
        AllowedIpRangeCreated: 'Red de la oficina agregada',
        AllowedIpRangeDeactivated: 'Red de la oficina desactivada',
        InvitationSent: 'Invitación enviada',
        // BLK-F1-009 part 9e: human resources asked for the invitation of a worker by e-mail, a first one or again; the worker host records
        // `InvitationSent` once the e-mail went out.
        InvitationRequested: 'Invitación por correo pedida',
        InvitationActivated: 'Invitación activada',
        GeofenceCreated: 'Zona para registrar creada',
        GeofenceChanged: 'Zona para registrar modificada',
        GeofenceDeactivated: 'Zona para registrar desactivada',
        WorkScheduleCreated: 'Horario creado',
        WorkScheduleVersionAdded: 'Nueva versión de un horario',
        HolidayCalendarCreated: 'Calendario de festivos creado',
        HolidayCalendarUpdated: 'Calendario de festivos modificado',
        HolidayCalendarEntriesReplaced: 'Días de un calendario de festivos cambiados',
        ScheduleAssignmentCreated: 'Horario asignado',
        ScheduleAssignmentEnded: 'Fin de una asignación de horario',
        WorkModeAssigned: 'Modalidad de trabajo asignada',
        HybridPatternCreated: 'Calendario híbrido creado',
        HybridPatternUpdated: 'Calendario híbrido modificado',
        PrivacyNoticeCreated: 'Aviso de privacidad creado',
        PrivacyNoticeSaved: 'Borrador del aviso de privacidad guardado',
        PrivacyNoticeVersionPublished: 'Versión del aviso de privacidad publicada',
        PrivacyNoticeAcknowledged: 'Aviso de privacidad mostrado al trabajador',
        ConsentGranted: 'Consentimiento otorgado',
        ConsentRevoked: 'Consentimiento revocado',
        AgreementCreated: 'Convenio creado',
        AgreementDraftSaved: 'Borrador del convenio guardado',
        AgreementVersionPublished: 'Versión del convenio publicada',
        AgreementVersionRetired: 'Versión del convenio retirada',
        AgreementAccepted: 'Convenio aceptado',
        AgreementDeclined: 'Convenio no aceptado',
        AgreementAcceptanceRecorded: 'Aceptación del convenio registrada por RH',
        DpaAccepted: 'Contrato de encargo aceptado',
        ExportRequested: 'Exportación pedida',
        ExportDownloadLinkIssued: 'Enlace de descarga generado',
        ExportDownloaded: 'Archivo de una exportación descargado',
        ExportCancelled: 'Exportación cancelada',
        CorrectionProposed: 'Corrección propuesta',
        CorrectionWithdrawn: 'Corrección retirada',
        CorrectionRequested: 'Corrección pedida por el trabajador',
        CorrectionAccepted: 'Corrección aceptada',
        CorrectionRejected: 'Corrección rechazada',
        CorrectionResolved: 'Corrección resuelta por la empresa',
        CorrectionApprovedAsIs: 'Corrección aprobada tal cual',
        CorrectionApprovedWithChanges: 'Corrección aprobada con cambios',
        CorrectionNoResponse: 'Corrección sin respuesta en el plazo',
        PunchReviewReopened: 'Revisión de un marcaje reabierta',
        PunchEditAttempted: 'Intento de modificar un marcaje',
        ApprovalApproved: 'Solicitud aprobada',
        ApprovalRejected: 'Solicitud rechazada',
        SensitiveDataAccessed: 'Acceso a datos sensibles',
        LegalHoldPlaced: 'Retención por litigio creada',
      },
      entityNames: {
        Employer: 'Razón social',
        EmployerRegistration: 'Registro patronal',
        WorkSite: 'Centro de trabajo',
        Department: 'Área',
        Team: 'Equipo',
        RoleAssignment: 'Asignación de rol',
        VerificationRule: 'Regla de verificación',
        PolicyGroup: 'Grupo de políticas',
        PolicyValue: 'Valor de política',
        AllowedIpRange: 'Red de la oficina',
        Invitation: 'Invitación',
        Geofence: 'Zona para registrar',
        Employee: 'Trabajador',
        WorkSchedule: 'Horario',
        HolidayCalendar: 'Calendario de festivos',
        ScheduleAssignment: 'Asignación de horario',
        WorkModeAssignment: 'Modalidad de trabajo',
        HybridPattern: 'Calendario híbrido',
        PrivacyNotice: 'Aviso de privacidad',
        PrivacyNoticeVersion: 'Versión del aviso de privacidad',
        ConsentEvent: 'Consentimiento',
        TimeRecordingAgreement: 'Convenio',
        TimeRecordingAgreementVersion: 'Versión del convenio',
        AgreementAcceptance: 'Aceptación del convenio',
        DpaAcceptance: 'Aceptación del contrato de encargo',
        ExportJob: 'Exportación',
        Punch: 'Marcaje',
        PunchCorrection: 'Corrección',
        ApprovalStep: 'Paso de una aprobación',
      },
      fields: {
        status: 'Estado',
        name: 'Nombre',
        code: 'Clave',
        kind: 'Tipo',
        label: 'Etiqueta',
        title: 'Título',
        legalName: 'Denominación o razón social',
        displayName: 'Nombre para mostrar',
        givenNames: 'Nombre o nombres',
        familyName: 'Primer apellido',
        secondFamilyName: 'Segundo apellido',
        email: 'Correo',
        phone: 'Celular',
        rfc: 'RFC',
        employeeNumber: 'Número de empleado',
        registrationNumber: 'Registro patronal',
        employerId: 'Id de la razón social',
        workSiteId: 'Id del centro de trabajo',
        departmentId: 'Id del área',
        parentId: 'Id del área superior',
        teamId: 'Id del equipo',
        employeeId: 'Id del trabajador',
        userId: 'Id de la persona',
        managerEmployeeId: 'Id del jefe directo',
        position: 'Puesto',
        hireDate: 'Fecha de ingreso',
        terminationDate: 'Fecha de baja',
        terminationReasonCode: 'Motivo de la baja',
        role: 'Rol',
        scopeType: 'Tipo de alcance',
        scopeId: 'Id del alcance',
        validFrom: 'Vigente desde',
        validTo: 'Vigente hasta',
        timeZone: 'Zona horaria',
        address: 'Domicilio',
        fiscalAddress: 'Domicilio fiscal',
        latitude: 'Latitud',
        longitude: 'Longitud',
        cidr: 'Red (CIDR)',
        reasonCode: 'Motivo',
        reference: 'Referencia',
        templateId: 'Id de la plantilla',
        templateCode: 'Plantilla',
        templateVersion: 'Versión de la plantilla',
        includeCoordinates: 'Incluye coordenadas exactas',
        includeSelfies: 'Incluye fotos',
        includeSensitive: 'Datos sensibles incluidos',
        coordinates: 'Coordenadas exactas',
        selfies: 'Fotos',
        sensitiveJustification: 'Justificación de los datos sensibles',
        versionNumber: 'Número de versión',
        version: 'Versión',
        id: 'Id',
        shape: 'Forma',
        center: 'Centro (latitud, longitud)',
        radiusM: 'Radio en metros',
        vertices: 'Vértices (latitud, longitud)',
        contentSha256: 'SHA-256 del contenido',
        channel: 'Canal',
        purpose: 'Finalidad',
        granted: 'Otorgado',
        workMode: 'Modalidad de trabajo',
        overtimeRestricted: 'Horas extra restringidas',
        weeklyScheduledMinutes: 'Minutos programados por semana',
        fileId: 'Archivo',
        expiresAt: 'Vence',
        changeId: 'Id del cambio',
        from: 'Desde',
        to: 'Hasta',
        workSiteIds: 'Ids de los centros de trabajo',
        employeeIds: 'Ids de los trabajadores',
        assignment: 'Adscripción',
        employment: 'Relación laboral',
        manager: 'Jefe directo',
        member: 'Integrante',
        entry: 'Día',
        previous: 'Anterior',
      },
    },
    settings: {
      title: 'Configuración',
      screens: 'Pantallas de configuración',
      assistant: 'Lo mínimo para empezar a registrar jornadas y lo que todavía falta.',
      employers: 'Los patrones de tu organización con su RFC y su domicilio fiscal.',
      sites:
        'Los centros de trabajo con su domicilio, su zona horaria y las razones sociales que operan ahí.',
      network: 'Las redes de la oficina desde las que un registro en la web queda verificado.',
      structure: 'El árbol de áreas de tu organización, sus equipos y los jefes directos.',
      schedules: 'Las plantillas de horario y a quién se asigna cada una.',
      policies:
        'Las reglas de verificación, los grupos de políticas y la política de cada persona.',
      roles: 'Las personas de tu organización con sus roles, su alcance y su segundo factor.',
      agreements:
        'El convenio del registro electrónico y el aviso de privacidad de cada razón social, con sus secciones obligatorias y sus versiones, y el contrato de encargo del tratamiento de datos.',
      privacy:
        'La retención por litigio: los congelamientos de la depuración de datos que pide un juicio, una inspección o una auditoría.',
    },
    // UX-132 "Verificación pública" (RF-AUT-004; BLK-F1-031 part 31f): the public page, without a session, for whoever received a document or an
    // evidence package. The package is read in the browser; only the code, or the manifest and its signature, go to the platform.
    verify: {
      title: 'Verificar un documento',
      intro:
        'Comprueba que un documento o un paquete probatorio de Jornada es auténtico y que nadie lo cambió. No necesitas una cuenta.',
      code: {
        heading: 'Con el folio o el código',
        label: 'Folio o código de verificación',
        help: 'Está impreso en el documento, como V7Q2-K9M4-XP3D. Puedes escribirlo con mayúsculas o minúsculas, con espacios o con guiones.',
        invalid:
          'Escribe el código de 12 caracteres (como V7Q2-K9M4-XP3D) o el folio completo del documento.',
        submit: 'Verificar código',
        region: 'Resultado del código',
      },
      package: {
        heading: 'Con el paquete o el manifiesto',
        help: 'Elige el paquete probatorio (.zip) tal como lo recibiste, o su manifest.json con su manifest.jws. Tu navegador compara cada archivo con el manifiesto; a la plataforma solo se envían el manifiesto y su firma.',
        drop: 'Arrastra aquí el paquete, o el manifiesto con su firma',
        dropping: 'Suelta los archivos aquí',
        choose: 'Elegir archivo',
        chosen: 'Elegiste: {{names}}',
        none: 'Todavía no eliges ningún archivo.',
        submit: 'Verificar el paquete',
        region: 'Resultado del paquete',
        required: 'Elige el paquete (.zip), o el manifiesto con su firma.',
        invalidChoice: 'Elige un solo paquete .zip, o el manifest.json con su manifest.jws.',
        missingSignature: 'Elige también el manifest.jws que acompaña al manifiesto.',
        missingManifest: 'Elige también el manifest.json que acompaña a la firma.',
      },
      progress: {
        code: 'Consultando el código…',
        reading: 'Comparando los archivos del paquete con su manifiesto…',
        asking: 'Consultando el manifiesto y su firma…',
      },
      result: {
        authentic: 'Auténtico — generado el {{date}} por {{employer}} · {{records}}',
        authenticWithoutRecords: 'Auténtico — generado el {{date}} por {{employer}}',
        authenticOnly: 'Auténtico',
        records: '{{formatted}} registro',
        records_many: '{{formatted}} registros',
        records_other: '{{formatted}} registros',
        documentKind: 'Documento: {{kind}}',
        authenticCode:
          'La plataforma tiene un documento vigente con ese código o folio. Compara estos datos con los del documento que tienes.',
        authenticPackage:
          'Los {{count}} archivos coinciden con su manifiesto, y la plataforma reconoce el manifiesto y su firma.',
        authenticPackage_one:
          'El archivo coincide con su manifiesto, y la plataforma reconoce el manifiesto y su firma.',
        authenticManifest:
          'La plataforma reconoce el manifiesto y su firma. Los archivos no se compararon: para eso, elige el paquete .zip completo.',
        noMatch: 'No coincide',
        noMatchWith: 'No coincide · {{path}}',
        noMatchCode:
          'No hay un documento vigente con ese código o folio. Revisa que lo escribiste como aparece en el documento.',
        noMatchPackage:
          'Los archivos coinciden con su manifiesto, pero la plataforma no reconoce el manifiesto o su firma: no es un paquete vigente que haya generado Jornada.',
        noMatchManifest:
          'La plataforma no reconoce el manifiesto o su firma: no es un paquete vigente que haya generado Jornada.',
        mismatch:
          'El paquete no es el que se generó: estos archivos no coinciden con su manifiesto. No se envió nada a la plataforma.',
        more: 'Y {{count}} archivo más.',
        more_many: 'Y {{count}} archivos más.',
        more_other: 'Y {{count}} archivos más.',
        notCheckedTitle: 'No se pudo comparar · {{path}}',
        notChecked:
          'Este navegador no compara archivos de más de 256 MiB, y el paquete no se verificó. Verifícalo con jornada-verify.',
        otherVersionTitle: 'Este manifiesto es de otra versión',
        otherVersion:
          'Esta página lee los manifiestos de la versión 1. Verifica el paquete con jornada-verify.',
        notZipTitle: 'Este archivo no es un paquete que podamos leer',
        notZip:
          'Elige el .zip del paquete tal como lo descargaste, sin abrirlo ni volver a comprimirlo.',
        noManifestTitle: 'El paquete no trae manifest.json',
        noManifest:
          'Todo paquete probatorio de Jornada lo trae. Revisa que elegiste el .zip correcto.',
        fileErrorTitle: 'No pudimos leer el archivo',
        fileError: 'Vuelve a elegirlo. Si lo moviste o cambió mientras se leía, elige el nuevo.',
        unsupportedTitle: 'Este navegador no puede leer el paquete',
        unsupported:
          'Usa una versión reciente de Chrome, Edge, Firefox o Safari, o verifica el manifiesto con su firma.',
        tooLargeTitle: 'No pudimos consultar este manifiesto',
        tooLarge:
          'Pesa más de lo que la plataforma recibe en línea. Verifica con el folio o el código del documento, o con jornada-verify.',
        rateLimitedTitle: 'Espera antes de volver a intentarlo',
        rateLimited:
          'Se hicieron muchas verificaciones desde tu red: el límite es de 10 cada 15 minutos. Vuelve a intentarlo en {{count}} segundo.',
        rateLimited_many:
          'Se hicieron muchas verificaciones desde tu red: el límite es de 10 cada 15 minutos. Vuelve a intentarlo en {{count}} segundos.',
        rateLimited_other:
          'Se hicieron muchas verificaciones desde tu red: el límite es de 10 cada 15 minutos. Vuelve a intentarlo en {{count}} segundos.',
        rateLimitedNoTime:
          'Se hicieron muchas verificaciones desde tu red: el límite es de 10 cada 15 minutos. Vuelve a intentarlo en unos minutos.',
        offlineTitle: 'Sin conexión',
        offline: 'No pudimos llegar a la plataforma. Revisa tu conexión y vuelve a intentarlo.',
        failedTitle: 'No pudimos verificar',
        failed: 'Algo falló de nuestro lado. Vuelve a intentarlo más tarde.',
        filesMatched:
          'Los {{count}} archivos sí coinciden con su manifiesto; falta la respuesta de la plataforma.',
        filesMatched_one:
          'El archivo sí coincide con su manifiesto; falta la respuesta de la plataforma.',
        howTo: 'Cómo verificar por tu cuenta',
      },
      finding: {
        DuplicateEntry: '{{path}}: está más de una vez en el paquete.',
        CaseCollision: '{{path}}: otro archivo tiene el mismo nombre con otras mayúsculas.',
        UnreadableEntry: '{{path}}: no se pudo leer del .zip (está dañado o cifrado).',
        TooLarge: '{{path}}: no se comparó, porque pesa más de 256 MiB.',
        ManifestMalformed: '{{path}}: no tiene la forma de un manifiesto de Jornada.',
        MissingFile: '{{path}}: el manifiesto lo lista y falta en el paquete.',
        ExtraFile: '{{path}}: está en el paquete y el manifiesto no lo lista.',
        SizeMismatch: '{{path}}: su tamaño no es el del manifiesto.',
        Sha256Mismatch: '{{path}}: su contenido cambió (su SHA-256 no es el del manifiesto).',
        MissingSignature: '{{path}}: falta la firma del manifiesto.',
        MissingManifest: '{{path}}: falta el manifiesto.',
      },
      kinds: {
        AuthorityExport: 'Paquete probatorio para la autoridad',
        EmployeeCertificate: 'Constancia de registro de jornada',
        VacationStatement: 'Estado de vacaciones',
        PayrollExport: 'Exportación para la nómina',
      },
      months: {
        jan: 'ene',
        feb: 'feb',
        mar: 'mar',
        apr: 'abr',
        may: 'may',
        jun: 'jun',
        jul: 'jul',
        aug: 'ago',
        sep: 'sep',
        oct: 'oct',
        nov: 'nov',
        dec: 'dic',
      },
      howTo: {
        heading: 'Cómo verificar por tu cuenta',
        intro:
          'No tienes que confiar en esta página: el paquete trae todo lo necesario para verificarlo sin conexión, con herramientas comunes. Su LEEME.txt explica cada paso.',
        files:
          'Los archivos. Calcula el SHA-256 y el tamaño de cada archivo y compáralos con su entrada de files en manifest.json: con sha256sum en Linux, shasum -a 256 en macOS o Get-FileHash en PowerShell. No debe faltar ni sobrar ninguno.',
        signature:
          'La firma. manifest.jws es una firma ES256 de los bytes exactos de manifest.json. Se verifica con la llave pública de su kid, que la plataforma publica en el conjunto de llaves.',
        keys: 'Ver las llaves públicas (JWKS)',
        chain:
          'La cadena. jornada-verify y el verificador de referencia en Python recalculan la cadena de hashes, las pruebas de inclusión y los anclajes diarios, sin conexión.',
        privacy:
          'Del paquete, esta página solo envía manifest.json y manifest.jws, para que la plataforma busque su huella y compruebe la firma. Los demás archivos no salen de tu navegador.',
      },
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
    kpi: {
      title: 'Indicadores',
      present: 'Presentes / Programados',
      presentValue: '{{present}} de {{scheduled}}',
      notRegistered: 'Sin registrar',
      openList: 'Ver lista',
      agreement: 'Convenio aceptado',
      trend: '↑ {{points}} pts vs. noviembre',
      disputed: 'Jornadas en disputa',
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
