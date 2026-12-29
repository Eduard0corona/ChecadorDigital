import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { Alert, Button, ScrollView, StyleSheet, Text, TextInput, View } from 'react-native';
import type { ReactElement, ReactNode } from 'react';

import {
  emptyResults,
  describeError,
  resultsToJson,
  TEST_TITLES,
  withTestEntry,
} from './src/core/results';
import type { HarnessResults, Json, PhoneDescription, TestEntry, TestId } from './src/core/results';
import { slugifyModel } from './src/core/vector-file';
import { createContext } from './src/harness/context';
import type { HarnessContext } from './src/harness/context';
import { copyToClipboard, shareFile } from './src/harness/export';
import { documentUri } from './src/harness/files';
import { describePhone } from './src/harness/phone';
import { loadSavedResults, saveResults } from './src/harness/store';
import { runKeyPersistenceCheck, runT1 } from './src/harness/t1-key';
import { runT2 } from './src/harness/t2-sign';
import { compareClockTest, loadClockStart, startClockTest } from './src/harness/t3-clock';
import { runT4 } from './src/harness/t4-sqlcipher';
import { runAppAttest, runKeyAttestation, runPlayIntegrity } from './src/harness/t5-attestation';

interface JobOutput {
  entry: TestEntry;
  artifacts?: Record<string, Json>;
}

export default function App(): ReactElement {
  const initialPhone = useMemo<PhoneDescription>(() => describePhone(), []);
  const [phone, setPhone] = useState<PhoneDescription>(initialPhone);
  const [results, setResults] = useState<HarnessResults>(() => emptyResults(initialPhone));
  const [busy, setBusy] = useState<string | null>(null);
  const [message, setMessage] = useState<string>('');
  const [cloudProjectNumber, setCloudProjectNumber] = useState<string>('');
  const [clockStartText, setClockStartText] = useState<string>('(sin leer)');
  const [showJson, setShowJson] = useState<boolean>(false);
  // Latest results, readable from async code without waiting for a render.
  const resultsRef = useRef<HarnessResults>(results);

  const context = useMemo<HarnessContext>(() => createContext(phone), [phone]);

  const commit = useCallback(async (next: HarnessResults): Promise<void> => {
    resultsRef.current = next;
    setResults(next);
    await saveResults(next);
  }, []);

  const refreshClockStart = useCallback(async (): Promise<void> => {
    try {
      const start = await loadClockStart();
      setClockStartText(
        start === null
          ? 'No hay inicio guardado'
          : `Inicio guardado: boot ${start.bootId}, monotonico ${start.monotonicNs} ns, reloj ${new Date(start.wallClockEpochMs).toISOString()}`,
      );
    } catch (error) {
      setClockStartText(`No se pudo leer el inicio: ${describeError(error).message}`);
    }
  }, []);

  // Restore what a previous run (or a run before a reboot) left in the document directory and in SecureStore.
  useEffect(() => {
    void (async () => {
      const saved = await loadSavedResults();
      if (saved !== null) {
        resultsRef.current = { ...saved, phone: initialPhone };
        setResults(resultsRef.current);
      }
      await refreshClockStart();
    })();
  }, [initialPhone, refreshClockStart]);

  const execute = useCallback(
    async (id: TestId, label: string, job: () => Promise<JobOutput>): Promise<void> => {
      setBusy(label);
      setMessage('');
      try {
        const output = await job();
        await commit(
          withTestEntry({ ...resultsRef.current, phone }, id, output.entry, output.artifacts),
        );
        setMessage(`${label}: ${output.entry.status}`);
      } catch (error) {
        // An unexpected exception is evidence too: it is recorded as a failed test instead of being lost.
        const summary = describeError(error);
        const entry: TestEntry = {
          status: 'fail',
          finishedAt: '',
          summary: `Unexpected exception: ${summary.code ?? summary.name}: ${summary.message}`,
          data: { error: { ...summary } },
        };
        await commit(withTestEntry({ ...resultsRef.current, phone }, id, entry));
        setMessage(`${label}: EXCEPCION ${summary.message}`);
      } finally {
        setBusy(null);
      }
    },
    [commit, phone],
  );

  const modelReady = slugifyModel(phone.model).length > 0;
  const t2File = results.tests.t2?.data.vectorFile;
  const vectorFileName = typeof t2File === 'string' ? t2File : null;
  const isAndroid = phone.platform === 'android';

  const entryLine = (id: TestId): string => {
    const entry = results.tests[id];
    return entry === undefined ? 'sin ejecutar' : `${entry.status.toUpperCase()}: ${entry.summary}`;
  };

  const disabled = busy !== null;

  return (
    <ScrollView contentContainerStyle={styles.container}>
      <Text style={styles.title}>Jornada device-keys: spike BLK-F0-002</Text>
      <Text>
        {phone.platform} | {phone.osVersion} | app {phone.appVersion}
      </Text>
      <Text style={styles.label}>Modelo (va en el nombre del archivo; en iOS escribelo)</Text>
      <TextInput
        style={styles.input}
        value={phone.model}
        onChangeText={(model) => {
          setPhone({ ...phone, model });
        }}
        autoCapitalize="none"
        autoCorrect={false}
        placeholder="p. ej. Pixel 8, iPhone 15 Pro"
      />
      <Text>
        Archivo de vectores:{' '}
        {modelReady
          ? `device-${phone.platform}-${slugifyModel(phone.model)}-AAAAMMDD.json`
          : '(falta el modelo)'}
      </Text>
      {busy !== null && <Text style={styles.busy}>Trabajando: {busy}</Text>}
      {message !== '' && <Text style={styles.message}>{message}</Text>}

      <Section title={TEST_TITLES.t1} status={entryLine('t1')}>
        <Button
          title="Ejecutar T1"
          disabled={disabled}
          onPress={() => {
            void execute('t1', 'T1', () => runT1(context));
          }}
        />
        <Text>{entryLine('t1b')}</Text>
        <Button
          title="T1b: comprobar llaves de una instalación previa"
          disabled={disabled}
          onPress={() => {
            void execute('t1b', 'T1b', async () => ({
              entry: await runKeyPersistenceCheck(context),
            }));
          }}
        />
      </Section>

      <Section title={TEST_TITLES.t2} status={entryLine('t2')}>
        <Button
          title="Firmar 100 sobres y exportar"
          disabled={disabled || !modelReady}
          onPress={() => {
            void execute('t2', 'T2', () =>
              runT2(context, ({ done, total }) => {
                setMessage(`Firmando ${String(done)}/${String(total)}`);
              }),
            );
          }}
        />
        <Button
          title="Compartir archivo de vectores"
          disabled={disabled || vectorFileName === null}
          onPress={() => {
            if (vectorFileName === null) return;
            void shareFile(documentUri(vectorFileName), vectorFileName).catch((error: unknown) => {
              setMessage(`No se pudo compartir: ${describeError(error).message}`);
            });
          }}
        />
      </Section>

      <Section title={TEST_TITLES.t3} status={entryLine('t3')}>
        <Text>{clockStartText}</Text>
        <Button
          title="Iniciar (guardar reloj)"
          disabled={disabled}
          onPress={() => {
            void execute('t3', 'T3 iniciar', async () => {
              const { entry } = await startClockTest(context);
              await refreshClockStart();
              return { entry };
            });
          }}
        />
        <Button
          title="Comparar"
          disabled={disabled}
          onPress={() => {
            void execute('t3', 'T3 comparar', async () => {
              const outcome = await compareClockTest(context, resultsRef.current.tests.t3);
              if ('error' in outcome) throw new Error(outcome.error);
              return { entry: outcome.entry };
            });
          }}
        />
      </Section>

      <Section title={TEST_TITLES.t4} status={entryLine('t4')}>
        <Button
          title="Ejecutar T4"
          disabled={disabled}
          onPress={() => {
            void execute('t4', 'T4', async () => ({ entry: await runT4(context) }));
          }}
        />
      </Section>

      {isAndroid ? (
        <>
          <Section title={TEST_TITLES.t5a} status={entryLine('t5a')}>
            <Button
              title="Ejecutar Key Attestation"
              disabled={disabled}
              onPress={() => {
                void execute('t5a', 'T5a', () => runKeyAttestation(context));
              }}
            />
          </Section>
          <Section title={TEST_TITLES.t5b} status={entryLine('t5b')}>
            <Text style={styles.label}>Numero del proyecto de Google Cloud (solo digitos)</Text>
            <TextInput
              style={styles.input}
              value={cloudProjectNumber}
              onChangeText={setCloudProjectNumber}
              keyboardType="number-pad"
              autoCapitalize="none"
              autoCorrect={false}
              placeholder="p. ej. 123456789012"
            />
            <Button
              title="Ejecutar Play Integrity"
              disabled={disabled || !/^\d+$/.test(cloudProjectNumber.trim())}
              onPress={() => {
                void execute('t5b', 'T5b', () => runPlayIntegrity(context, cloudProjectNumber));
              }}
            />
          </Section>
        </>
      ) : (
        <Section title={TEST_TITLES.t5c} status={entryLine('t5c')}>
          <Button
            title="Ejecutar App Attest"
            disabled={disabled}
            onPress={() => {
              void execute('t5c', 'T5c', () => runAppAttest(context));
            }}
          />
        </Section>
      )}

      <Section
        title="Exportar resultados"
        status="Copia o comparte el JSON con todos los resultados"
      >
        <Button
          title="Copiar resultados (JSON)"
          disabled={disabled}
          onPress={() => {
            void copyToClipboard(resultsToJson({ ...results, phone })).then(
              () => {
                setMessage('Resultados copiados al portapapeles');
              },
              (error: unknown) => {
                setMessage(`No se pudo copiar: ${describeError(error).message}`);
              },
            );
          }}
        />
        <Button
          title="Compartir resultados (archivo)"
          disabled={disabled}
          onPress={() => {
            void (async () => {
              const uri = await saveResults({ ...results, phone });
              await shareFile(uri, 'jornada-spike-results.json');
            })().catch((error: unknown) => {
              setMessage(`No se pudo compartir: ${describeError(error).message}`);
            });
          }}
        />
        <Button
          title={showJson ? 'Ocultar JSON' : 'Ver JSON (sin artefactos)'}
          onPress={() => {
            setShowJson(!showJson);
          }}
        />
        <Button
          title="Reiniciar resultados"
          color="#b00020"
          disabled={disabled}
          onPress={() => {
            Alert.alert(
              'Reiniciar resultados',
              'Se borran los resultados guardados (no las llaves ni los archivos exportados).',
              [
                { text: 'Cancelar', style: 'cancel' },
                {
                  text: 'Borrar',
                  style: 'destructive',
                  onPress: () => {
                    void commit(emptyResults(phone));
                  },
                },
              ],
            );
          }}
        />
        {showJson && (
          <Text selectable style={styles.json}>
            {resultsToJson({ ...results, phone, artifacts: {} })}
          </Text>
        )}
      </Section>
    </ScrollView>
  );
}

function Section(props: { title: string; status: string; children: ReactNode }): ReactElement {
  return (
    <View style={styles.section}>
      <Text style={styles.sectionTitle}>{props.title}</Text>
      <Text style={styles.status}>{props.status}</Text>
      <View style={styles.buttons}>{props.children}</View>
    </View>
  );
}

// Deliberately plain: this is a measuring instrument, not a product screen (no final texts, no design).
const styles = StyleSheet.create({
  container: { padding: 16, paddingTop: 56, gap: 8 },
  title: { fontSize: 18, fontWeight: '600' },
  label: { marginTop: 8 },
  input: { borderWidth: 1, borderColor: '#888', padding: 8 },
  busy: { color: '#0050c8' },
  message: { color: '#444' },
  section: { marginTop: 16, gap: 4, borderTopWidth: 1, borderTopColor: '#ccc', paddingTop: 8 },
  sectionTitle: { fontWeight: '600' },
  status: { color: '#333' },
  buttons: { gap: 8, marginTop: 4 },
  json: { fontFamily: 'monospace', fontSize: 10 },
});
