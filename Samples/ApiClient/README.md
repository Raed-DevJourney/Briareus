# API Client samples

Both drafts use a small local HTTP fixture implemented with Python 3 and the standard library. The fixture binds only to `127.0.0.1` and stores no data.

1. Run `python echo_server.py` in this folder.
2. Open **API Client**, select **Open draft**, and load `get-health.json`.
3. Select **Send** to inspect the formatted body, HTTP headers, and elapsed time. The draft checks HTTP status and the JSON field `/state`.
4. Open `post-echo.json`. Use **Body** to see the JSON request. It uses `{{$guid}}` to create a unique test identifier every time you send.
5. Inspect **History** to reload either request without sending. Use **Save draft** or **Save response** when you want a file.
6. Stop the fixture with Ctrl+C in its terminal.

To try migration, select **Import Postman**, open `sample.postman_collection.json`, and choose a request on the **Imported** tab. Select **Load into request**, review the draft, and select **Send** when ready.

Drafts store request data as plain JSON. Put real authentication values and environment variables in **Session**. Use a `{{name}}` reference when a draft needs a session value.
