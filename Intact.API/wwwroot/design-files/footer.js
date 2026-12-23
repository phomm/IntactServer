async function loadFooter() {
    const response = await fetch("footer.html");
    if (!response.ok) {
        throw new Error(`Failed to load footer: ${response.status} ${response.statusText}`);
    }

    document.body.insertAdjacentHTML("beforeend", await response.text());
}

loadFooter().catch(error => console.error("Unable to load the site footer.", error));
