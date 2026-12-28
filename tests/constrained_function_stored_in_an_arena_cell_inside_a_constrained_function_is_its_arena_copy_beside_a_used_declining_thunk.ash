// expect: used! 0 2048 4109 30083000
// A constrained local function stored in an arena cell (`Some(pairUp)`, `[pairUp, pairUp]`, a
// constructor's field) inside a function that is itself constrained is the counted closure its
// dictionary stage built, of a type that keeps the enclosing function's type variables. The cell
// released nothing and no owner kept the closure: it stayed live with its environment, the
// captured string and its copy of the dictionary. The cell stores the closure's arena copy and the
// counted closure is released. Read through constrained values at Int and at Float, in 0, 1, 2
// and 2,000 rounds, with a result built after 1,000 further allocations. Beside a used declining thunk.
type Held(a) =
    | Held(Str, a)

let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let recursive noise (n: Int) (acc: List(Str)) =
    if n == 0
    then Ashes.Collection.List.length(acc)
    else noise(n - 1)(Ashes.Text.fromInt(n) + "zzzzzzzzzzzzzzzz" :: acc)

let make (xs: List(Str)) =
    (let tag =
        match xs with
            | h :: _ -> h + "!"
            | [] -> "none"
    in
        let pairUp x = (x + x, tag)
        in Some(pairUp))

let makeList (xs: List(Str)) =
    (let tag =
        match xs with
            | h :: _ -> h + "?"
            | [] -> "none"
    in
        let pairUp x = (x + x, tag)
        in [pairUp, pairUp])

let makeHeld (xs: List(Str)) =
    (let tag =
        match xs with
            | h :: _ -> h + "#"
            | [] -> "none"
    in
        let pairUp x = (x + x, tag)
        in Held("h")(pairUp))

let makeEither (c: Bool) (xs: List(Str)) =
    (let tag =
        match xs with
            | h :: _ -> h + "@"
            | [] -> "none"
    in
        let pairUp x = (x + x, tag)
        in
            if c
            then Some(pairUp)
            else None)

let kept = make(["a" + Ashes.Text.fromInt(7), "cd"])

let keptList = makeList(["l" + Ashes.Text.fromInt(8)])

let keptHeld = makeHeld(["h" + Ashes.Text.fromInt(9)])

let keptYes = makeEither(true)(["e" + Ashes.Text.fromInt(1)])

let keptNo = makeEither(false)(["e" + Ashes.Text.fromInt(2)])

let once (n: Int) =
    match kept with
        | Some(f) ->
            let s = noise(1000)([])
            in
                match f(n + s) with
                    | (v, t) -> v + Ashes.Text.byteLength(t)
        | None -> 0

let onceFloat (n: Int) =
    match kept with
        | Some(f) ->
            match f(1.5) with
                | (v, t) ->
                    Ashes.Text.byteLength(t) + (if v > 2.5
                    then n
                    else 0)
        | None -> 0

let onceList (n: Int) =
    match keptList with
        | f :: g :: _ ->
            match (f(n), g(n + 1)) with
                | ((v, t), (w, u)) -> v + w + Ashes.Text.byteLength(t + u)
        | _ -> 0

let onceHeld (n: Int) =
    match keptHeld with
        | Held(label, f) ->
            match (f(n), f(n + 2)) with
                | ((v, t), (w, u)) -> v + w + Ashes.Text.byteLength(t + u + label)

let onceEither (n: Int) =
    (match keptYes with
        | Some(f) ->
            match f(n) with
                | (v, t) -> v + Ashes.Text.byteLength(t)
        | None -> 7) + (match keptNo with
        | Some(f) ->
            match f(n) with
                | (v, t) -> v + Ashes.Text.byteLength(t)
        | None -> 7)

let recursive loop (n: Int) (acc: Int) =
    if n == 0
    then acc
    else loop(n - 1)(acc + once(n) + onceFloat(n) + onceList(n) + onceHeld(n) + onceEither(n))

Ashes.IO.print(usedThunk(0) + " " + Ashes.Text.fromInt(loop(0)(0)) + " " + Ashes.Text.fromInt(loop(1)(0)) + " " + Ashes.Text.fromInt(loop(2)(0)) + " " + Ashes.Text.fromInt(loop(2000)(0)))
