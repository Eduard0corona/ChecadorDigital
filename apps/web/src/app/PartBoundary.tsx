import { Component, type ReactNode } from 'react';

export interface PartBoundaryProps {
  /** What takes the place of the part when it fails: a notice that says what to do without it. */
  fallback: ReactNode;
  children: ReactNode;
}

interface PartBoundaryState {
  failed: boolean;
}

/**
 * Keeps the page when an optional part of it fails, such as a `lazy` chunk that does not download (an old hash after a deploy, or no network) or a
 * map without WebGL: the error stops here and `fallback` takes the part's place, instead of going up to the route, whose error page would replace
 * the whole page and lose what the person wrote in its form. Only for a part the page works without; a part the page needs fails with the route.
 */
export class PartBoundary extends Component<PartBoundaryProps, PartBoundaryState> {
  override state: PartBoundaryState = { failed: false };

  static getDerivedStateFromError(): PartBoundaryState {
    return { failed: true };
  }

  override render() {
    return this.state.failed ? this.props.fallback : this.props.children;
  }
}
