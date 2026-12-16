/* Shared offline 3D welcome scene. Perspective projection, lit meshes and depth sorting;
   no remote assets, WebGL dependency, location access or live fleet data. */
(() => {
    'use strict';
    const canvas = document.querySelector('[data-cargo-scene]');
    if (!canvas) return;
    const ctx = canvas.getContext('2d');
    if (!ctx) return;
    // No motion in the app (only the KPI cards move): the scene is drawn once, as with reduced motion.
    const motion = { matches: true, addEventListener() {} };
    let width = 1, height = 1, frame = 0, visible = true, paused = false, elapsed = 0, last = 0;
    let pointerX = 0, pointerY = 0, yaw = -0.56, pitch = 0.62, scale = 1;
    let faces = [];
    const palette = { ground: '#102c32', edge: '#21434a', road: '#24424a', lime: '#b9f779', truck: '#ddede6', teal: '#36cdb2' };
    const project = ([x, y, z]) => {
        const a = x * Math.cos(yaw) - z * Math.sin(yaw);
        const b = x * Math.sin(yaw) + z * Math.cos(yaw);
        const depth = b * Math.cos(pitch) + y * Math.sin(pitch);
        const perspective = 950 / (950 - depth);
        return [width * 0.5 + a * perspective * scale,
            height * 0.54 - (y * Math.cos(pitch) - b * Math.sin(pitch)) * perspective * scale, depth];
    };
    const shade = (hex, light) => {
        const n = parseInt(hex.slice(1), 16);
        return `rgb(${Math.round((n >> 16) * light)},${Math.round(((n >> 8) & 255) * light)},${Math.round((n & 255) * light)})`;
    };
    function polygon(points, color, light = 1, stroke = false) {
        const p = points.map(project);
        faces.push({ p, color: shade(color, light), stroke, depth: p.reduce((n, v) => n + v[2], 0) / p.length });
    }
    function box(x, y, z, w, h, d, color) {
        const p = [[x-w/2,y,z-d/2],[x+w/2,y,z-d/2],[x+w/2,y,z+d/2],[x-w/2,y,z+d/2],
            [x-w/2,y+h,z-d/2],[x+w/2,y+h,z-d/2],[x+w/2,y+h,z+d/2],[x-w/2,y+h,z+d/2]];
        [[0,1,5,4],[1,2,6,5],[2,3,7,6],[3,0,4,7],[4,5,6,7]].forEach((f,i) =>
            polygon(f.map(j => p[j]), color, [0.57,0.72,0.82,0.66,1][i]));
    }
    function wheel(x, y, z) {
        const r = 9, depth = 5, count = 12;
        const ring = side => Array.from({length: count}, (_,i) => {
            const a = i / count * Math.PI * 2;
            return [x + Math.cos(a)*r, y + Math.sin(a)*r, z + side*depth/2];
        });
        const a = ring(-1), b = ring(1);
        polygon(a, '#13232a'); polygon(b, '#13232a');
        for(let i=0;i<count;i++) polygon([a[i],a[(i+1)%count],b[(i+1)%count],b[i]], '#24363b', 0.7);
        for (const side of [-1,1]) {
            polygon(Array.from({length: count},(_,i) => {
                const t = i/count*Math.PI*2;
                return [x+Math.cos(t)*4.5,y+Math.sin(t)*4.5,z+side*3];
            }), '#9eb7b8');
        }
    }
    function terminal(x,z,w,d,h) {
        box(x, 7, z, w, h, d, '#29535a');
        box(x, 7+h, z, w+4, 3, d+4, '#48757a');
        for(let i=-1;i<=1;i++) {
            box(x+i*w/4, 10, z+d/2+0.6, 11, h*0.52, 1, '#122c33');
            box(x+i*w/4, 13+h*0.52, z+d/2+1, 11, 2, 1, palette.lime);
        }
        box(x, 12+h, z, w*0.66, 2, d*0.5, '#36616b');
    }
    function truck(x, bob) {
        // Tractor + trailer, actual separate faces, six visible axles and glazing.
        box(x-19, 16+bob, 0, 113, 7, 37, '#162b31');
        box(x-30, 25+bob, 0, 91, 43, 37, palette.truck);
        box(x-30, 69+bob, 0, 93, 2, 39, '#f4f9ec');
        box(x-30, 30+bob, 19, 84, 4, 1, palette.teal);
        box(x-30, 30+bob, -19, 84, 4, 1, palette.teal);
        for(let i=0;i<9;i++) box(x-70+i*10, 36+bob, 19.2, 0.8, 28, 0.6, '#afc9c1');
        box(x+38, 22+bob, 0, 35, 39, 36, palette.lime);
        box(x+34, 60+bob, 0, 29, 7, 34, '#d4ff9c');
        box(x+56, 42+bob, 0, 0.8, 14, 29, '#133840');
        box(x+39, 44+bob, 18.2, 22, 12, 0.8, '#17434a');
        box(x+39, 44+bob, -18.2, 22, 12, 0.8, '#17434a');
        box(x+57, 28+bob, 0, 2, 9, 24, '#264239');
        for(const z of [-13,13]) box(x+58, 25+bob, z, 2, 4, 7, '#fff9d1');
        for(const axle of [-61,-43,16,43]) for(const z of [-20,20]) wheel(x+axle,16,z);
    }
    function line(points, color, lineWidth = 1, dashed = false) {
        ctx.beginPath(); points.map(project).forEach((p,i) => i ? ctx.lineTo(p[0],p[1]) : ctx.moveTo(p[0],p[1]));
        ctx.strokeStyle = color; ctx.lineWidth = lineWidth*scale;
        ctx.setLineDash(dashed ? [5*scale,9*scale] : []); ctx.stroke(); ctx.setLineDash([]);
    }
    function label(text, point, color) {
        const p = project(point);
        ctx.font = `600 ${Math.max(9,11*scale)}px system-ui`;
        ctx.textAlign = 'center'; ctx.fillStyle = color; ctx.fillText(text,p[0],p[1]);
    }
    function draw() {
        ctx.clearRect(0,0,width,height);
        yaw = -0.58 + (motion.matches || paused ? 0 : Math.sin(elapsed*0.16)*0.13) + pointerX*0.16;
        pitch = 0.62 + pointerY*0.09;
        // Floating plan grid below the diorama.
        for(let i=-420;i<=420;i+=42) {
            line([[i,-32,-310],[i,-32,310]], 'rgba(91,157,158,.12)');
            line([[-420,-32,i],[420,-32,i]], 'rgba(91,157,158,.12)');
        }
        faces = [];
        box(0,-18,0,570,22,355,palette.ground);
        box(0,-21,0,574,3,359,palette.teal);
        box(0,4,0,570,3,70,palette.road);
        box(-165,4,0,58,3,355,palette.road);
        box(175,4,0,58,3,355,palette.road);
        for(let i=-275;i<280;i+=27) box(i,7,0,12,0.5,1.5,'#96b6b9');
        for(const z of [-35,35]) box(0,7,z,570,1,1.8,palette.teal);
        terminal(-48,-100,118,65,36);
        terminal(77,102,94,72,27);
        // Stacked containers and a distribution tower.
        for(let i=0;i<3;i++) {
            box(-246,7+i*16,90,42,15,24,i%2 ? palette.teal : '#42767d');
            box(-245,7,-95+i*28,43,17,22,'#42767d');
        }
        box(242,7,-105,31,65,39,'#2c575f');
        box(242,72,-105,38,5,46,palette.lime);
        box(242,50,-105,32,15,40,'#71a6a5');
        for(const x of [-130,135]) for(const z of [-47,47]) {
            box(x,7,z,2,41,2,'#567c7c');
            box(x,48,z,9,2,5,palette.lime);
        }
        const travel = motion.matches || paused ? 0 : Math.sin(elapsed*0.24)*68;
        truck(travel, motion.matches || paused ? 0 : Math.sin(elapsed*8)*0.35);
        faces.sort((a,b) => a.depth-b.depth);
        for(const face of faces) {
            ctx.beginPath(); face.p.forEach((p,i) => i ? ctx.lineTo(p[0],p[1]) : ctx.moveTo(p[0],p[1]));
            ctx.closePath(); ctx.fillStyle = face.color; ctx.fill();
        }
        line([[-274,9,36],[175,9,36],[175,9,151]], 'rgba(185,247,121,.9)', 2);
        // Pulses travel along the route outside the driving lane.
        for(let i=0;i<5;i++) {
            const v = ((elapsed*35+i*108)%540)-270;
            const p = project([v,10,36]);
            ctx.beginPath(); ctx.arc(p[0],p[1],2.8*scale,0,Math.PI*2);
            ctx.fillStyle = '#daffad'; ctx.fill();
        }
        label('BEOGRAD',[-215,14,154],'#a9c4c6');
        label('NOVI SAD',[195,14,154],'#b9f779');
        label('PROMAP CARGO',[0,99,0],'#f2f8ed');
    }
    function resize() {
        const rect = canvas.getBoundingClientRect();
        width = Math.max(1,rect.width); height = Math.max(1,rect.height);
        const dpr = Math.min(devicePixelRatio || 1, 1.75);
        canvas.width = Math.round(width*dpr); canvas.height = Math.round(height*dpr);
        ctx.setTransform(dpr,0,0,dpr,0,0);
        scale = Math.min(width/710,height/470); draw();
    }
    function tick(time) {
        frame = 0;
        if (!visible || document.hidden || paused || motion.matches) { last = 0; return; }
        if (last && time-last<30) { frame=requestAnimationFrame(tick); return; }
        if (last) elapsed += Math.min((time-last)/1000,0.1);
        last=time; draw(); frame=requestAnimationFrame(tick);
    }
    function resume() {
        if (frame) cancelAnimationFrame(frame);
        last=0; frame=0; draw();
        if (visible && !document.hidden && !paused && !motion.matches) frame=requestAnimationFrame(tick);
    }
    canvas.addEventListener('pointermove', e => {
        if (e.pointerType!=='mouse' || motion.matches || paused) return;
        const r=canvas.getBoundingClientRect();
        pointerX=(e.clientX-r.left)/r.width-0.5; pointerY=(e.clientY-r.top)/r.height-0.5;
    });
    canvas.addEventListener('pointerleave', () => { pointerX=pointerY=0; });
    document.querySelector('[data-scene-pause]')?.addEventListener('click', e => {
        paused=!paused; e.currentTarget.setAttribute('aria-pressed',String(paused));
        e.currentTarget.textContent=paused ? 'Pokreni animaciju' : 'Pauziraj animaciju'; resume();
    });
    new ResizeObserver(resize).observe(canvas);
    if ('IntersectionObserver' in window) new IntersectionObserver(entries => {
        visible=entries[0].isIntersecting; resume();
    }).observe(canvas);
    document.addEventListener('visibilitychange',resume);
    motion.addEventListener('change',resume);
    window.addEventListener('pagehide',()=>{ cancelAnimationFrame(frame); frame=0; });
    window.addEventListener('pageshow',resume);
    resize(); resume();
})();
