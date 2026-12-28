// expect: used! / // // / 1006 | s2/w1 s2/w1/w1 s2/s2/w1 s2/w1 1006 | s2!/w2,w1 s2!/w2,w1/w2,w1 s2!/s2!/w2,w1 s2!/w2,w1 1006 | s2!!,s2!!,s2!!,s2!,s2/w12,w11,w10,w9,w8,w7,w6,w5,w4,w3,w2,w1 s2!!,s2!!,s2!!,s2!,s2/w12,w11,w10,w9,w8,w7,w6,w5,w4,w3,w2,w1/w12,w11,w10,w9,w8,w7,w6,w5,w4,w3,w2,w1 s2!!,s2!!,s2!!,s2!,s2/s2!!,s2!!,s2!!,s2!,s2/w12,w11,w10,w9,w8,w7,w6,w5,w4,w3,w2,w1 s2!!,s2!!,s2!!,s2!,s2/w12,w11,w10,w9,w8,w7,w6,w5,w4,w3,w2,w1 1006 | 1260
// A loop over a list threads a tuple of two lists and returns them inside a nested tuple
// (`((xs, acc), 1)`): the inner tuple is part of the loop's result although the outer one lowers
// it out of tail position, so it takes arena copies of the state's parts as a tail-position tuple
// does, and the caller owns the nested result before it releases the walked list with its heads.
// Also three levels deep, with the whole state inside, beside an integer, and from a caller loop;
// the parts are read after 1,000 further allocations.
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
                | [] -> ((xs, acc), 1)
                | w :: rest ->
                    drive(rest)((bump(Ashes.Text.byteLength(w))(xs), w :: acc))

let recursive deeper ws state =
    match state with
        | (xs, acc) ->
            match ws with
                | [] -> (((xs, acc), 1), (acc, 2))
                | w :: rest ->
                    deeper(rest)((bump(Ashes.Text.byteLength(w))(xs), w :: acc))

let recursive whole ws state =
    match state with
        | (xs, acc) ->
            match ws with
                | [] -> ((xs, state), 1)
                | w :: rest ->
                    whole(rest)((bump(Ashes.Text.byteLength(w))(xs), w :: acc))

let recursive mixed ws state =
    match state with
        | (xs, acc) ->
            match ws with
                | [] -> ((xs, 1), acc)
                | w :: rest ->
                    mixed(rest)((bump(Ashes.Text.byteLength(w))(xs), w :: acc))

let j xs = Ashes.Text.join(",")(xs)

let run n =
    (let ws = mk(n)([])
    in
        match drive(ws)(([], [])) with
            | ((xs, acc), one) ->
                match deeper(ws)(([], [])) with
                    | (((dx, da), d1), (da2, d2)) ->
                        match whole(ws)(([], [])) with
                            | ((wx, (wy, wa)), w1) ->
                                match mixed(ws)(([], [])) with
                                    | ((mx, m1), ma) ->
                                        let c = churn(1000)([])
                                        in j(xs) + "/" + j(acc) + " " + j(dx) + "/" + j(da) + "/" + j(da2) + " " + j(wx) + "/" + j(wy) + "/" + j(wa) + " " + j(mx) + "/" + j(ma) + " " + Ashes.Text.fromInt(c + one + d1 + d2 + w1 + m1))

let recursive callerLoop k total =
    if k == 0
    then total
    else
        match drive(mk(k % 5)([]))(([], [])) with
            | ((xs, acc), one) -> callerLoop(k - 1)(total + Ashes.Collection.List.length(xs) + Ashes.Collection.List.length(acc) + one)

Ashes.IO.print(usedThunk(Unit) + " " + run(0) + " | " + run(1) + " | " + run(2) + " | " + run(12) + " | " + Ashes.Text.fromInt(callerLoop(300)(0)))
