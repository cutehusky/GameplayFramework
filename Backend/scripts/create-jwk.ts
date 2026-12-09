import { createHash, generateKeyPairSync } from 'node:crypto';

// Run with Node.js 22.18+ and keep stdout private: it contains the signing key.
const { privateKey } = generateKeyPairSync('rsa', { modulusLength: 2048 });
const jwk = privateKey.export({ format: 'jwk' });
const thumbprint = JSON.stringify({ e: jwk.e, kty: 'RSA', n: jwk.n });
const kid: string = createHash('sha256').update(thumbprint).digest('base64url');

process.stdout.write(JSON.stringify({
    ...jwk,
    alg: 'RS256',
    use: 'sig',
    kid,
    key_ops: ['sign'],
}) + '\n');
