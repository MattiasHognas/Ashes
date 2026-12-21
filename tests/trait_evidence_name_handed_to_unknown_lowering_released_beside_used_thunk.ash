// expect: used! __y_7 __y_8 3 3893
// The declining helper is used: called once, its result printed before the rest.
// A name found in a list of entries (`Some(binding)`) goes into an arena cell (`Var(binding)`) handed to
// an unknown lowering function whose record result keeps the name. The cell's retained reference
// is released before the function returns its counted record; the names are read after 1,000
// allocations.
type Ex =
    | Var(Str)
    | Lit(Int)

type St =
    | entries: List((Str, Int, Str, Str))
    | request: Int

type Lowered =
    | state: St
    | name: Str
    | error: Maybe(Str)

let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let shownThunk = Ashes.IO.write(usedThunk(0) + " ")

let withRequest (r: Int) (state: St) = state with request = r

let success (name: Str) (state: St) = Lowered(state = state, name = name, error = None)

let recursive active (method: Str) (entries: List((Str, Int, Str, Str))) =
    match entries with
        | [] -> None
        | (_trait, _ty, entryMethod, binding) :: rest ->
            if entryMethod == method
            then Some(binding)
            else active(method)(rest)

let build (method: Str) lower (state: St) =
    match active(method)(state.entries) with
        | Some(binding) ->
            match state
            |> withRequest(0)
            |> lower(Var(binding)) with
                | Lowered { state = readState, name = name, error = None } ->
                    readState
                    |> withRequest(state.request)
                    |> success(name)
                | failed -> failed
        | None -> Lowered(state = state, name = "none", error = Some("missing"))

let keepName (e: Ex) (state: St) =
    match e with
        | Var(s) -> Lowered(state = state, name = s, error = None)
        | Lit(_i) -> Lowered(state = state, name = "lit", error = None)

let recursive noise (n: Int) (acc: Int) =
    if n == 0
    then acc
    else noise(n - 1)(acc + Ashes.Text.byteLength("n" + Ashes.Text.fromInt(n)))

let probe (k: Int) = build("b")(keepName)(St(entries = [("T", 1, "a", "__x_" + Ashes.Text.fromInt(k)), ("T", 1, "b", "__y_" + Ashes.Text.fromInt(k))], request = 3))

let first = probe(7)

let second = probe(8)

let total = noise(1000)(0)

match (first, second) with
    | (Lowered { name = a, state = s }, Lowered { name = b }) -> Ashes.IO.print(a + " " + b + " " + Ashes.Text.fromInt(s.request) + " " + Ashes.Text.fromInt(total))
