import { providerOutcome, providerSignInAddress } from './provider-sign-in';

describe('sign-in through a provider', () => {
  it('starts at the API, with the address to come back to', () => {
    expect(providerSignInAddress('sso', '/sign-in?returnTo=%2Flibrary')).toBe(
      '/api/v1/auth/oidc/sso?return_to=%2Fsign-in%3FreturnTo%3D%252Flibrary',
    );
    expect(providerSignInAddress('a/b', '/')).toBe('/api/v1/auth/oidc/a%2Fb?return_to=%2F');
    expect(providerSignInAddress('sso', '/library', true)).toBe(
      '/api/v1/auth/oidc/sso/link?return_to=%2Flibrary',
    );
  });

  it('carries an invitation, and none when there is none', () => {
    expect(providerSignInAddress('sso', '/sign-in', false, 'a+b/c')).toBe(
      '/api/v1/auth/oidc/sso?return_to=%2Fsign-in&invitation=a%2Bb%2Fc',
    );
    expect(providerSignInAddress('sso', '/sign-in', false, '')).toBe(
      '/api/v1/auth/oidc/sso?return_to=%2Fsign-in',
    );
  });

  it('reads the outcome the API wrote, and a word it does not know as a failure', () => {
    expect(providerOutcome('linked')).toBe('linked');
    expect(providerOutcome('unavailable')).toBe('unavailable');
    expect(providerOutcome('something-new')).toBe('failed');
    expect(providerOutcome('')).toBeNull();
    expect(providerOutcome(null)).toBeNull();
  });
});
