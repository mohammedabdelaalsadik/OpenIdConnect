document.addEventListener("DOMContentLoaded", () => {
    const button = document.getElementById("loadProfile");
    const output = document.getElementById("profileResult");

    if (!button || !output) {
        return;
    }

    button.addEventListener("click", async () => {
        output.textContent = "Loading...";

        try {
            const response = await fetch("/api/profile", {
                headers: {
                    "Accept": "application/json"
                }
            });

            const text = await response.text();
            let formatted = text;

            try {
                formatted = JSON.stringify(JSON.parse(text), null, 2);
            } catch {
                formatted = text;
            }

            output.textContent = response.ok ? formatted : `HTTP ${response.status}\n${formatted}`;
        } catch (error) {
            output.textContent = `Request failed: ${error}`;
        }
    });
});
