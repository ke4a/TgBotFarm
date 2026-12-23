// Returns the browser's IANA time zone and keeps it in a cookie, so the server can show times in it from the first
// render of the next page load.
window.getBrowserTimeZone = async function () {
    const timeZone = Intl.DateTimeFormat().resolvedOptions().timeZone;
    await window.cookieStore.set({
        name: 'timeZone',
        value: timeZone,
        maxAge: 31536000,
        path: '/',
        sameSite: 'lax',
        secure: window.location.protocol === 'https:'
    });
    return timeZone;
}

// Whether the browser's default locale writes decimals with a comma, where spreadsheet applications expect CSV columns
// to be separated by semicolons.
window.usesDecimalComma = function () {
    return Intl.NumberFormat().formatToParts(1.5).some(part => part.type === 'decimal' && part.value === ',');
}

window.setDarkModePreferenceCookie = async function (value) {
    if (value !== 'true' && value !== 'false') {
        throw new Error('Invalid dark mode preference.');
    }

    await window.cookieStore.set({
        name: 'darkModePreference',
        value,
        maxAge: 31536000,
        path: '/',
        sameSite: 'lax',
        secure: window.location.protocol === 'https:'
    });
}
