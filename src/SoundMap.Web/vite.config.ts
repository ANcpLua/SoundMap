import {defineConfig} from 'vite';
import react from '@vitejs/plugin-react';
export default defineConfig({plugins:[react()],build:{outDir:'../SoundMap.App/wwwroot',emptyOutDir:true}});
