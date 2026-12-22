// expect: used! / 1000 / 1000 / 1000 /0 | s2/w1 1000 w1/s2 1000 s2/s2 1000 s2/1 | s2!/w2,w1 1000 w2,w1/s2! 1000 s2!/s2! 1000 s2!/2 | s2!!,s2!!,s2!!,s2!,s2/w12,w11,w10,w9,w8,w7,w6,w5,w4,w3,w2,w1 1000 w12,w11,w10,w9,w8,w7,w6,w5,w4,w3,w2,w1/s2!!,s2!!,s2!!,s2!,s2 1000 s2!!,s2!!,s2!!,s2!,s2/s2!!,s2!!,s2!!,s2!,s2 1000 s2!!,s2!!,s2!!,s2!,s2/12
// A loop over a list threads a tuple of two lists whose element types are unresolved where the loop
// body is lowered (the state starts as `([], [])`): one is rebuilt by a call that reads the walked
// head, the other is consed onto with it. The exit rebuilds the tuple from the state's parts, which
// took a provisional string copy that became a plain read once the type resolved: the tuple has to
// keep its own reference, since the exit releases the state. The parts are read after 1,000 further
// allocations, also swapped, twice and as a list of the head's lengths.
// Beside a used declining thunk.
let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let recursive bump k xs =
    match xs with
        | [] -> ["s" + Ashes.Text.fromInt(k)]
        | x :: rest ->
            if Ashes.Text.byteLength(x) == k
            then x + "!" :: rest
            else x :: bump(k)(rest)

let recursive churn n acc =
    if n == 0
    then Ashes.Collection.List.length(acc)
    else churn(n - 1)("c" + Ashes.Text.fromInt(n) :: acc)

let recursive mk n acc =
    if n == 0
    then acc
    else mk(n - 1)("w" + Ashes.Text.fromInt(n % 91) :: acc)

let recursive drive ws state =
    match state with
        | (xs, acc) ->
            match ws with
                | [] -> (xs, acc)
                | w :: rest ->
                    drive(rest)((bump(Ashes.Text.byteLength(w))(xs), w :: acc))

let recursive swapped ws state =
    match state with
        | (xs, acc) ->
            match ws with
                | [] -> (acc, xs)
                | w :: rest ->
                    swapped(rest)((bump(Ashes.Text.byteLength(w))(xs), w :: acc))

let recursive twice ws state =
    match state with
        | (xs, acc) ->
            match ws with
                | [] -> (xs, xs)
                | w :: rest ->
                    twice(rest)((bump(Ashes.Text.byteLength(w))(xs), w :: acc))

let recursive lengths ws state =
    match state with
        | (xs, acc) ->
            match ws with
                | [] -> (xs, acc)
                | w :: rest ->
                    lengths(rest)((bump(Ashes.Text.byteLength(w))(xs), Ashes.Text.byteLength(w) :: acc))

let show pair =
    match pair with
        | (xs, acc) ->
            let c = churn(1000)([])
            in Ashes.Text.join(",")(xs) + "/" + Ashes.Text.join(",")(acc) + " " + Ashes.Text.fromInt(c)

let showLengths pair =
    match pair with
        | (xs, acc) ->
            Ashes.Text.join(",")(xs) + "/" + Ashes.Text.fromInt(Ashes.Collection.List.length(acc))

let run n =
    (let ws = mk(n)([])
    in
        show(drive(ws)(([], []))) + " " + show(swapped(ws)(([], []))) + " " + show(twice(ws)(([], []))) + " " + showLengths(lengths(ws)(([], []))))

Ashes.IO.print(usedThunk(Unit) + " " + run(0) + " | " + run(1) + " | " + run(2) + " | " + run(12))
