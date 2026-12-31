import { defineConfig } from '@hey-api/openapi-ts';

export default defineConfig({
  input: 'openapi.json',
  output: { path: 'packages/data/src/lib/models/api-types', entryFile: false },
  plugins: ['@hey-api/typescript'],
});
