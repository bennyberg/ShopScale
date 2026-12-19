// Dev server only (npm start): forwards /api to a running gateway, so the browser sees one origin,
// like nginx does in the container. Compose's gateway is on 8080 (the default); for Aspire run
//   API_URL=http://localhost:5080 npm start
export default {
  '/api': {
    target: process.env['API_URL'] ?? 'http://localhost:8080',
    secure: false,
  },
};
