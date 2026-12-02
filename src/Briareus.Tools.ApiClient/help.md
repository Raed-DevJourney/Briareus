# API Client

The API Client sends one HTTP or GraphQL request at a time and shows you everything about the response. Requests can be saved as drafts, built from variables, and checked automatically against the result you expect.

## When to use it

- Call a REST or GraphQL endpoint while you build or debug it.
- Reproduce a request with exact headers, query values, and body.
- Check a response's status, timing, and a value inside its JSON.
- Open requests from a Postman collection without installing Postman.

## Quick start

1. Choose a method, such as **GET**, and type the full address, starting with `http://` or `https://`.
2. Select **Send**.
3. Read the status, time, and size above the response, then the body below.
4. Select **Save draft** to keep the request for later.

Nothing is sent until you select **Send**. Opening, importing, and editing never contact the endpoint.

## Build the request

Use the tabs under **Request**.

### Query

- **Add row** appends a name and value. Clear the **Use** box to leave a row out without deleting it.
- **Split URL query** moves a query string you pasted into the address into editable rows.
- Rows are encoded for you and added to any query already in the address. Repeated names are kept.

### Headers

Add one row per header. Put credentials in **Session** instead, or refer to a variable in the value.

### Body

Choose the format: **No body**, **JSON**, **XML**, **HTML**, **YAML**, **Plain text**, **Form URL encoded**, **Multipart form**, **Binary file**, or **GraphQL**.

- For **GraphQL**, write the query in the editor and the variables, as a JSON object, in **GraphQL variables (JSON)**.
- For **Multipart form** and **Binary file**, select **Add files**. Set the field name, and optionally the content type, before you add each file.

## Session: credentials, variables, and transport

The **Session** tab holds settings that are kept in memory and never written to a draft.

- **HTTP version**: **Automatic**, or exactly **HTTP/1.1**, **HTTP/2**, or **HTTP/3**.
- **Timeout (seconds)**: from 1 to 300.
- **Authentication**: **Bearer token**, **Basic authentication**, **API key header**, or **API key query**.
- **Session variables**: one `NAME=value` per line. Lines that start with `#` are comments. **Open .env** loads them from a file.

### Use variables

Write `{{NAME}}` in the address, a header, or the body. The value is filled in when you send.

| Built-in variable | Value |
| --- | --- |
| `{{$guid}}` | A new GUID |
| `{{$timestamp}}` | The current time, as seconds since the start of 1970 in UTC |
| `{{$randomInt}}` | A random whole number from 0 to 999 |
| `{{$randomEmail}}` | A random address at `example.invalid`, which can never receive mail |

## Check the response automatically

On the **Checks** tab, fill in any of these. Blank checks are skipped.

| Check | Example |
| --- | --- |
| **Expected HTTP status** | `200` |
| **Maximum response time (ms)** | `500` |
| **JSON Pointer** with **Expected JSON value** | `/data/0/id` and `42`, or `/name` and `"Ada"` |

The checks run when a response arrives. **Evaluate current response** runs them again without sending.

## Read the response

- The body tab shows text. Type in the search box and select **Find next** to locate text.
- **Format** pretty-prints JSON and XML. Clear it to see the body exactly as it arrived.
- The headers tab lists headers, content details, and trailers.
- **Save response** writes the complete response to a file, including content that is not text.
- A redirect is shown as a response. Send a new request to the address in its `Location` header to follow it.

## Drafts, history, and Postman

- **Save draft** and **Open draft** keep a request as a JSON file. A draft stores variable names, not their values, and leaves out credentials and selected files.
- **History** lists the requests of this session with status and timing. **Load into request** restores one without sending it.
- **Import Postman** reads a Postman v2 collection. Choose a request on the **Imported** tab to load it.
- **New** clears the draft and its credentials.

## Limits

| Item | Limit |
| --- | --- |
| Response kept | 32 MiB |
| Response text shown | The first 128 KiB. Use **Save response** for the rest |
| Files sent in one request | 64 MiB |
| Draft file | 2 MiB |
| Postman collection | 8 MiB and 256 requests |
| Timeout | 1 to 300 seconds |

## Privacy and safety

- A request goes only to the address you entered, and only when you select **Send**.
- Tokens, passwords, and variable values stay in memory and are not saved in drafts.
- Invisible and text-direction characters in a JSON response are shown as `\u` codes so that a response cannot disguise its content.

## Troubleshooting

| Problem | What to do |
| --- | --- |
| The address is refused | Enter a complete address, including `http://` or `https://` |
| The request times out | Raise **Timeout (seconds)** on the **Session** tab, or check that the server is reachable |
| `{{NAME}}` appears in the request unchanged | Define `NAME` in **Session variables**. Names are matched exactly |
| A JSON check fails unexpectedly | **Expected JSON value** must be valid JSON. Put text in double quotes |
| The body looks cut off | Only the first 128 KiB is displayed. Select **Save response** |
