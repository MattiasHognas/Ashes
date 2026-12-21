// expect: used! 12 18 3893
// The declining helper is used: called once, its result printed before the rest.
// A name matched out of `Some(binding)` goes into an arena cell (`Var(binding)`) handed to an unknown
// function whose record result keeps the name and is dropped before an integer is returned. The
// cell's retained reference is released after that drop.
type Ex =
    | Var(Str)
    | Lit(Int)

type St =
    | entries: List((Str, Str))
    | n: Int

type Lowered =
    | state: St
    | temp: Int
    | name: Str

let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let shownThunk = Ashes.IO.write(usedThunk(0) + " ")

let recursive active (name: Str) (entries: List((Str, Str))) =
    match entries with
        | [] -> None
        | (key, binding) :: rest ->
            if key == name
            then Some(binding)
            else active(name)(rest)

let build (name: Str) lower (state: St) =
    match active(name)(state.entries) with
        | Some(binding) ->
            match state |> lower(Var(binding)) with
                | Lowered { temp = temp, name = kept } -> temp + Ashes.Text.byteLength(kept)
        | None -> 0

let lowerEx (e: Ex) (state: St) =
    match e with
        | Var(s) -> Lowered(state = state, temp = state.n, name = s)
        | Lit(i) -> Lowered(state = state, temp = i, name = "lit")

let recursive noise (n: Int) (acc: Int) =
    if n == 0
    then acc
    else noise(n - 1)(acc + Ashes.Text.byteLength("n" + Ashes.Text.fromInt(n)))

let probe (k: Int) = build("b")(lowerEx)(St(entries = [("a", "__x_" + Ashes.Text.fromInt(k)), ("b", "__y_" + Ashes.Text.fromInt(k))], n = k))

let first = probe(7)

let second = probe(12)

let total = noise(1000)(0)

Ashes.IO.print(Ashes.Text.fromInt(first) + " " + Ashes.Text.fromInt(second) + " " + Ashes.Text.fromInt(total))
