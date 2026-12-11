'use strict';

const net = require('node:net');
const pipe = process.env.OTT_RECIPE41_PIPE;
if (!/^\\\\\.\\pipe\\OTT-Recipe41-[0-9a-f]{24}$/.test(pipe ?? '')) process.exit(2);
const socket = net.createConnection(pipe);
socket.on('error', error => { console.error(error.message); process.exitCode = 2; });
socket.on('close', () => process.stdin.pause());
socket.pipe(process.stdout);
process.stdin.pipe(socket);
