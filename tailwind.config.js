/** @type {import('tailwindcss').Config} */
module.exports = {
  content: [
    "./Pages/**/*.cshtml",
    "./wwwroot/js/**/*.js"
  ],
  theme: {
    extend: {
      colors: {
        pm: {
          bg: "#080f12",
          surface: "#102126",
          surfaceStrong: "#172b31",
          border: "#30474d",
          text: "#eaf3f1",
          muted: "#9baead",
          accent: "#2dd4bf",
          emerald: "#10b981",
          warning: "#fbbf24",
          danger: "#fb7185"
        }
      },
      fontFamily: {
        sans: ["Inter", "Segoe UI", "system-ui", "sans-serif"]
      },
      boxShadow: {
        'pm-soft': "0 16px 45px rgba(0,0,0,0.22)",
        'pm-glow': "0 0 30px rgba(0,0,0,0.12)"
      },
      borderRadius: {
        'pm': "12px",
        'pm-lg': "16px"
      },
      backdropBlur: {
        pm: "18px"
      }
    }
  },
  plugins: []
};
