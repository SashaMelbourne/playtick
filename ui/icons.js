// One 24-unit grid for the UI. Identical actions use the same glyph in every view.
const shareGlyph='<path d="M12 15V3m-5 5 5-5 5 5M6 11H3v8.5A1.5 1.5 0 0 0 4.5 21h15a1.5 1.5 0 0 0 1.5-1.5V11h-3"/>';
const icons={
 // Title bar. The eight teeth repeat every 45° around (12,12).
 settings:'<path d="M10 4.5 10.5 2.5 13.5 2.5 14 4.5 15.89 5.28 17.66 4.22 19.78 6.34 18.72 8.11 19.5 10 21.5 10.5 21.5 13.5 19.5 14 18.72 15.89 19.78 17.66 17.66 19.78 15.89 18.72 14 19.5 13.5 21.5 10.5 21.5 10 19.5 8.11 18.72 6.34 19.78 4.22 17.66 5.28 15.89 4.5 14 2.5 13.5 2.5 10.5 4.5 10 5.28 8.11 4.22 6.34 6.34 4.22 8.11 5.28Z"/><circle cx="12" cy="12" r="3.25"/>',
 min:'<path d="M5 12h14"/>',
 max:'<rect x="5" y="5" width="14" height="14" rx="1.5"/>',
 x:'<path d="M5.5 5.5l13 13m0-13-13 13"/>',

 // Overview and navigation.
 grid:'<rect x="3" y="3" width="7" height="7" rx="1.5"/><rect x="14" y="3" width="7" height="7" rx="1.5"/><rect x="3" y="14" width="7" height="7" rx="1.5"/><rect x="14" y="14" width="7" height="7" rx="1.5"/>',
 history:'<path d="M3 4v6h6M3 10a9 9 0 1 1 1.5 7M12 7v5l3 3"/>',
 clock:'<circle cx="12" cy="12" r="9"/><path d="M12 7v5l3 3"/>',
 dates:'<rect x="3" y="5" width="18" height="16" rx="1.5"/><path d="M7.5 3v4m9-4v4M3 10h18"/>',
 game:'<path d="M8 5h8c3 0 4 2 4.5 5l1.25 6.5c.5 2.75-2.25 4-4 2.25L15 16H9l-2.75 2.75c-1.75 1.75-4.5.5-4-2.25L3.5 10C4 7 5 5 8 5Z"/><path d="M6 10.5h4m-2-2v4"/><g stroke="none" fill="currentColor"><circle cx="15" cy="11.5" r="1.1"/><circle cx="17.5" cy="9" r="1.1"/></g>',
 search:'<circle cx="10.5" cy="10.5" r="7.5"/><path d="M16 16l5 5"/>',
 arrow:'<path d="M5 19 19 5M7 5h12v12"/>',
 back:'<path d="M20 12H4m7-7-7 7 7 7"/>',
 down:'<path d="m6 9 6 6 6-6"/>',
 check:'<path d="m4 12 5 5L20 6"/>',
 plus:'<path d="M4 12h16M12 4v16"/>',

 // Files, sharing and session controls.
 export:shareGlyph,
 share:shareGlyph,
 copy:'<rect x="8" y="8" width="13" height="13" rx="1.5"/><path d="M16 8V4.5A1.5 1.5 0 0 0 14.5 3h-10A1.5 1.5 0 0 0 3 4.5v10A1.5 1.5 0 0 0 4.5 16H8"/>',
 download:'<path d="M12 3v12m-5-5 5 5 5-5M3 15v4.5A1.5 1.5 0 0 0 4.5 21h15a1.5 1.5 0 0 0 1.5-1.5V15"/>',
 folder:'<path d="M3 6.5A1.5 1.5 0 0 1 4.5 5H10l2 2h7.5A1.5 1.5 0 0 1 21 8.5v9a1.5 1.5 0 0 1-1.5 1.5h-15A1.5 1.5 0 0 1 3 17.5ZM3 10.5h18"/>',
 sync:'<path d="M21 3v6h-6M3 21v-6h6M21 9a9.5 9.5 0 0 0-17 1m-1 5a9.5 9.5 0 0 0 17-1"/>',
 pause:'<path d="M8 5v14m8-14v14" stroke-width="2.5"/>',
 play:'<path d="M6 4v16l14-8Z"/>',
 steam:'<g fill="currentColor" stroke="none"><path d="M12 0C5.7 0 .55 4.9.06 11.1l6.44 2.66c.55-.38 1.23-.6 1.95-.6l.17.01 2.88-4.18v-.06a4.54 4.54 0 1 1 4.54 4.54h-.1l-4.11 2.94v.15a3.41 3.41 0 0 1-6.76.66L.46 15.3A12 12 0 1 0 12 0Z"/><path d="M7.05 18.27 5.57 17.66a2.59 2.59 0 1 0 1.42-3.45l1.55.64a1.86 1.86 0 1 1-1.49 3.42M19.07 8.93a3.03 3.03 0 1 1-6.06 0 3.03 3.03 0 0 1 6.06 0m-5.29 0a2.26 2.26 0 1 0 4.52 0 2.26 2.26 0 0 0-4.52 0"/></g>'
};
function icon(key,size=18){
 // Keep strokes legible at 14–16 px and light on the large empty-state illustration.
 const stroke=size<=16?2:size>=32?1.4:1.8;
 return `<svg width="${size}" height="${size}" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="${stroke}" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true">${icons[key]||''}</svg>`
}
