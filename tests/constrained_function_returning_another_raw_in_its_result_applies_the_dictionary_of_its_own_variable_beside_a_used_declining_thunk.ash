// expect: used! 42t abab2t 42txyxyxy 42t 42t 42t 6 1000 6
// A trait-constrained function returning another constrained function raw inside its result
// (a tuple, a list, a Some, through a `let` alias, in match arms), whose type variable is one of
// its own: the read is the inner function applied to the outer one's dictionary for that variable,
// chosen among two dictionaries of one trait by the binding's type, not the dictionary-taking
// closure called later with a plain argument. Beside a used declining thunk.
let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let recursive churn n acc =
    if n == 0
    then acc
    else churn(n - 1)("c" + Ashes.Text.fromInt(n) :: acc)

let pairUp x = (x + x, "t")

let tripleUp x = x + x + x

let quad x = (pairUp, x + x)

let pairs x = ([pairUp, pairUp], x + x)

let triple x = (pairUp, tripleUp, x + x)

let aliased x =
    (let p = pairUp
    in (p, x + x))

let wrapped x = (Some(pairUp), x + x)

let armed x =
    match x with
        | 0 -> (pairUp, x + x)
        | _ -> (pairUp, x + 1)

let make (tag: Str) =
    (let local x = (x + x, tag)
    in
        let quadLocal x = (local, x + x)
        in quadLocal)

let show (r: (Int, Str)) (w: Int) =
    match r with
        | (v, t) -> Ashes.Text.fromInt(v + w) + t

let first =
    match quad(1) with
        | (f, w) ->
            show(f(20))(w)

let second =
    match quad(1) with
        | (f, w) ->
            match f("ab") with
                | (v, t) -> v + Ashes.Text.fromInt(w) + t

let third =
    match triple(1) with
        | (f, g, w) ->
            show(f(20))(w) + g("xy")

let fourth =
    match pairs(1) with
        | (f :: _, w) ->
            show(f(20))(w)
        | ([], _) -> "empty"

let fifth =
    match aliased(1) with
        | (f, w) ->
            show(f(20))(w)

let sixth =
    match (armed(1), wrapped(1)) with
        | ((f, w), (Some(g), u)) ->
            match g(1) with
                | (v, _) ->
                    show(f(20))(w) + " " + Ashes.Text.fromInt(v + u + 2)
        | _ -> "none"

let recursive loop n acc =
    if n == 0
    then acc
    else
        match make("t" + Ashes.Text.fromInt(n))(n) with
            | (f, w) ->
                match f(1) with
                    | (v, t) -> loop(n - 1)(acc + v + w + Ashes.Text.byteLength(t))

let noise = churn(1000)([])

let looped = loop(1)(0)

Ashes.IO.print(usedThunk(Unit) + " " + first + " " + second + " " + third + " " + fourth + " " + fifth + " " + sixth + " " + Ashes.Text.fromInt(Ashes.Collection.List.length(noise)) + " " + Ashes.Text.fromInt(looped))
