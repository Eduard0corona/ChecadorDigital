import { useSession, useSessionStatus, useUpgradeRequired } from '../src/AppProviders';
import { HomeScreen } from '../src/screens/HomeScreen';
import {
  LoadingScreen,
  NotConfiguredScreen,
  UpdateRequiredScreen,
} from '../src/screens/MessageScreen';
import { SignInScreen } from '../src/screens/SignInScreen';

/** The first screen of the app (BLK-F0-011): the mandatory update, the sign-in or the start of the session, by the state of the session. */
export default function IndexScreen() {
  const session = useSession();
  const status = useSessionStatus();
  const upgradeRequired = useUpgradeRequired();

  if (upgradeRequired) {
    return <UpdateRequiredScreen />;
  }

  if (session === null) {
    return <NotConfiguredScreen />;
  }

  if (status === 'loading') {
    return <LoadingScreen />;
  }

  return status === 'signedIn' ? (
    <HomeScreen session={session} />
  ) : (
    <SignInScreen session={session} />
  );
}
