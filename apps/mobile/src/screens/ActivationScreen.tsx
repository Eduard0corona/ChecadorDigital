import { useEffect, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Button, HelperText, Text, TextInput } from 'react-native-paper';
import {
  ActivationInvalidError,
  ActivationRateLimitedError,
  activationHint,
  type ActivationClient,
  type InvitationCode,
  type StartedActivation,
} from '../auth/activation';
import type { Session } from '../auth/session';
import { InvitationQrScanner } from './InvitationQrScanner';
import { Screen } from './Screen';

/** The seconds before "Reenviar código" works again (UX-001). */
export const RESEND_AFTER_SECONDS = 60;

type Problem = 'invalid' | 'otpInvalid' | 'rateLimited' | 'offline' | 'passwordFailed';

type Step =
  | { kind: 'code' }
  | { kind: 'scan' }
  | { kind: 'otp'; invitation: InvitationCode; started: StartedActivation; resendAt: number }
  | { kind: 'password'; activationId: string };

/**
 * UX-001, step 1 of the 5 of F-01 (RF-ADM-008; BLK-F1-009 part 9j-1): the code and the employee number of the printed sheet or the invitation, the
 * one-time password when the identity host sends one, and then the page "Activa tu cuenta" of the identity host in the browser of the system, where
 * the person chooses a password; the authorization comes back with the session (05 §8.4 step 3). A code or a number that does not serve gets one message
 * whichever failed (SEC-027); a one-time password that does not serve gets its own. Every step after the code goes back to it.
 */
export function ActivationScreen({
  activation,
  session,
  onBack,
  now = Date.now,
}: {
  activation: ActivationClient;
  session: Session;
  onBack: () => void;
  now?: () => number;
}) {
  const { t } = useTranslation();
  const [code, setCode] = useState('');
  const [employeeNumber, setEmployeeNumber] = useState('');
  const [otp, setOtp] = useState('');
  const [step, setStep] = useState<Step>({ kind: 'code' });
  const [pending, setPending] = useState(false);
  const [problem, setProblem] = useState<Problem | null>(null);
  const [clock, setClock] = useState(now);

  // The countdown of "Reenviar código", once a second while there is one.
  useEffect(() => {
    if (step.kind !== 'otp') {
      return undefined;
    }

    const timer = setInterval(() => {
      setClock(now());
    }, 1000);
    return () => {
      clearInterval(timer);
    };
  }, [step.kind, now]);

  const failed = (error: unknown, invalid: Problem) => {
    setProblem(
      error instanceof ActivationInvalidError
        ? invalid
        : error instanceof ActivationRateLimitedError
          ? 'rateLimited'
          : 'offline',
    );
  };

  const run = (work: () => Promise<void>) => {
    setPending(true);
    setProblem(null);
    void work().finally(() => {
      setPending(false);
    });
  };

  // The browser of the system with the verified ticket: a closed browser or a failure leaves the step to try again (the ticket lasts 15 minutes).
  const choosePassword = async (activationId: string) => {
    setStep({ kind: 'password', activationId });
    try {
      await session.signIn(activationHint(activationId));
    } catch {
      setProblem('passwordFailed');
    }
  };

  // The code and the number typed, or read from the QR of the sheet (9j-2), or the same again for "Reenviar código".
  const start = (invitation: InvitationCode) => {
    run(async () => {
      try {
        const started = await activation.start(invitation);
        if (started.otpChannel === null) {
          await choosePassword(started.activationId);
          return;
        }

        setOtp('');
        setStep({
          kind: 'otp',
          invitation,
          started,
          resendAt: now() + RESEND_AFTER_SECONDS * 1000,
        });
        setClock(now());
      } catch (error) {
        failed(error, 'invalid');
      }
    });
  };

  // Back to the code and the number, as typed: a ticket that expired, an OTP sent to an old channel or a browser that never opened (UX-001).
  const restart = () => {
    setOtp('');
    setProblem(null);
    setStep({ kind: 'code' });
  };

  const scanned = (invitation: InvitationCode) => {
    setCode(invitation.code);
    setEmployeeNumber(invitation.employeeNumber);
    setStep({ kind: 'code' });
    start(invitation);
  };

  const verify = (started: StartedActivation) => {
    run(async () => {
      try {
        await choosePassword(await activation.verifyOtp(started.activationId, otp));
      } catch (error) {
        failed(error, 'otpInvalid');
      }
    });
  };

  const message = problem === null ? null : t(($) => $.mobile.activation[problem]);
  return (
    <Screen>
      <Text variant="labelLarge">{t(($) => $.mobile.activation.step)}</Text>
      <Text accessibilityRole="header" variant="headlineMedium">
        {t(($) => $.mobile.activation.title)}
      </Text>
      {step.kind === 'code' && (
        <>
          <Text variant="bodyLarge">{t(($) => $.mobile.activation.intro)}</Text>
          <TextInput
            accessibilityLabel={t(($) => $.mobile.activation.code)}
            autoCapitalize="characters"
            autoComplete="off"
            autoCorrect={false}
            label={t(($) => $.mobile.activation.code)}
            maxLength={9}
            mode="outlined"
            onChangeText={setCode}
            value={code}
          />
          <HelperText type="info" visible>
            {t(($) => $.mobile.activation.codeHelp)}
          </HelperText>
          <Button
            disabled={pending}
            icon="qrcode-scan"
            mode="outlined"
            onPress={() => {
              setProblem(null);
              setStep({ kind: 'scan' });
            }}
          >
            {t(($) => $.mobile.activation.scan)}
          </Button>
          <TextInput
            accessibilityLabel={t(($) => $.mobile.activation.employeeNumber)}
            autoCapitalize="characters"
            autoComplete="off"
            autoCorrect={false}
            label={t(($) => $.mobile.activation.employeeNumber)}
            maxLength={32}
            mode="outlined"
            onChangeText={setEmployeeNumber}
            value={employeeNumber}
          />
          <Button
            disabled={pending || code.trim().length === 0 || employeeNumber.trim().length === 0}
            loading={pending}
            mode="contained"
            onPress={() => {
              start({ code, employeeNumber });
            }}
          >
            {t(($) => $.mobile.activation.continue)}
          </Button>
          <Button disabled={pending} mode="text" onPress={onBack}>
            {t(($) => $.mobile.activation.back)}
          </Button>
        </>
      )}
      {step.kind === 'scan' && (
        <InvitationQrScanner
          onCancel={() => {
            setStep({ kind: 'code' });
          }}
          onScanned={scanned}
        />
      )}
      {step.kind === 'otp' && (
        <OtpStep
          clock={clock}
          onChange={setOtp}
          onResend={() => {
            start(step.invitation);
          }}
          onRestart={restart}
          onVerify={() => {
            verify(step.started);
          }}
          otp={otp}
          pending={pending}
          resendAt={step.resendAt}
          started={step.started}
        />
      )}
      {step.kind === 'password' && (
        <>
          <Text variant="bodyLarge">{t(($) => $.mobile.activation.password)}</Text>
          <Button
            disabled={pending}
            loading={pending}
            mode="contained"
            onPress={() => {
              run(() => choosePassword(step.activationId));
            }}
          >
            {t(($) => $.mobile.activation.createPassword)}
          </Button>
          <Text variant="bodyMedium">{t(($) => $.mobile.activation.passwordHelp)}</Text>
          <Button disabled={pending} mode="text" onPress={restart}>
            {t(($) => $.mobile.activation.restart)}
          </Button>
        </>
      )}
      {/* Only when there is one: a hidden HelperText stays in the tree with opacity 0, where a screen reader still finds it. */}
      {message !== null && (
        <HelperText accessibilityLiveRegion="polite" type="error" visible>
          {message}
        </HelperText>
      )}
    </Screen>
  );
}

/**
 * The one-time password: where it went, its six digits (pasted or filled by the system), "Reenviar código" after a minute, and the way back to the code.
 */
function OtpStep({
  started,
  otp,
  onChange,
  onVerify,
  onResend,
  onRestart,
  pending,
  clock,
  resendAt,
}: {
  started: StartedActivation;
  otp: string;
  onChange: (value: string) => void;
  onVerify: () => void;
  onResend: () => void;
  onRestart: () => void;
  pending: boolean;
  clock: number;
  resendAt: number;
}) {
  const { t } = useTranslation();
  const destination = started.otpDestination ?? '';
  const seconds = Math.max(0, Math.ceil((resendAt - clock) / 1000));
  return (
    <>
      <Text variant="bodyLarge">
        {started.otpChannel === 'Sms'
          ? t(($) => $.mobile.activation.otpSentSms, {
              destination: destination.replaceAll('•', ''),
            })
          : t(($) => $.mobile.activation.otpSentEmail, { destination })}
      </Text>
      <TextInput
        accessibilityLabel={t(($) => $.mobile.activation.otp)}
        autoComplete="sms-otp"
        inputMode="numeric"
        keyboardType="number-pad"
        label={t(($) => $.mobile.activation.otp)}
        maxLength={6}
        mode="outlined"
        onChangeText={(value) => {
          onChange(value.replace(/\D/g, ''));
        }}
        textContentType="oneTimeCode"
        value={otp}
      />
      <Button
        disabled={pending || otp.length !== 6}
        loading={pending}
        mode="contained"
        onPress={onVerify}
      >
        {t(($) => $.mobile.activation.verify)}
      </Button>
      <Button disabled={pending || seconds > 0} mode="text" onPress={onResend}>
        {seconds > 0
          ? t(($) => $.mobile.activation.resendIn, { seconds })
          : t(($) => $.mobile.activation.resend)}
      </Button>
      <Text variant="bodyMedium">{t(($) => $.mobile.activation.notYours)}</Text>
      <Button disabled={pending} mode="text" onPress={onRestart}>
        {t(($) => $.mobile.activation.restart)}
      </Button>
    </>
  );
}
