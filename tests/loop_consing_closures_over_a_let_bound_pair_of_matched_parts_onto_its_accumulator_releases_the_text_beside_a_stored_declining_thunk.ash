// expect: used! 365 386 407
// A loop binds a pair over a text and a list matched out of its parameter and conses a closure
// that reads the pair onto its accumulator: the text first or second, two closures over one pair,
// and the pair read in the loop as well.
// Beside a stored declining thunk the pair and the closure stay in the arena; the reference the
// pair took for the text was never given back. It is kept on a list until the closures are done.
let thunk f x =
    given (_u) -> f(x)

let storedThunks =
    [thunk(given (s: Str) -> s + "!")("used"), thunk(given (s: Str) -> s + "?")("kept")]

let usedThunk =
    match storedThunks with
        | t :: _ -> t
        | [] ->
            thunk(given (s: Str) -> s + "?")("none")

let recursive churn n acc =
    match n with
        | 0 -> acc
        | _ -> churn(n - 1)(Ashes.Text.fromInt(n) :: acc)

let size pair =
    match pair with
        | (s, js) -> Ashes.Text.byteLength(s) * 10 + Ashes.Collection.List.length(js)

let rsize pair =
    match pair with
        | (js, s) -> Ashes.Text.byteLength(s) * 10 + Ashes.Collection.List.length(js)

let recursive calls xs acc =
    match xs with
        | [] -> acc
        | f :: rest -> calls(rest)(acc + f(1))

let recursive textFirst i n last acc =
    if i == n
    then acc
    else
        match last with
            | (_s, h :: t) ->
                let v = (h, t)
                in
                    textFirst(i + 1)(n)(last)((given (x) -> size(v) + x) :: acc)
            | _ -> acc

let recursive textSecond i n last acc =
    if i == n
    then acc
    else
        match last with
            | (_s, h :: t) ->
                let v = (t, h)
                in
                    textSecond(i + 1)(n)(last)((given (x) -> rsize(v) + x) :: acc)
            | _ -> acc

let recursive twice i n last acc =
    if i == n
    then acc
    else
        match last with
            | (_s, h :: t) ->
                let v = (h, t)
                in
                    twice(i + 1)(n)(last)((given (x) -> size(v) + x) :: (given (x) -> size(v) * 2 + x) :: acc)
            | _ -> acc

let recursive readToo i n last acc =
    if i == n
    then acc
    else
        match last with
            | (_s, h :: t) ->
                let v = (h, t)
                in
                    if size(v) > 1000
                    then acc
                    else
                        readToo(i + 1)(n)(last)((given (x) -> size(v) + x) :: acc)
            | _ -> acc

let recursive leaves stop i n last acc =
    if i == n
    then acc
    else
        match last with
            | (_s, h :: t) ->
                let v = (h, t)
                in
                    if i == stop
                    then acc
                    else
                        leaves(stop)(i + 1)(n)(last)((given (x) -> size(v) + x) :: acc)
            | _ -> acc

let go k =
    (let start = (Ashes.Text.fromInt(12 + k), churn(6 + k)([]))
    in
        calls(leaves(0)(0)(4)(start)([]))(0) + calls(leaves(2)(0)(4)(start)([]))(0) + calls(leaves(3)(0)(4)(start)([]))(0) + calls(textFirst(0)(3)(start)([]))(0) + calls(textSecond(0)(3)(start)([]))(0) + calls(twice(0)(2)(start)([]))(0) + calls(readToo(0)(3)(start)([]))(0) + size(start))

Ashes.IO.print(usedThunk(Unit) + " " + Ashes.Text.fromInt(go(1)) + " " + Ashes.Text.fromInt(go(2)) + " " + Ashes.Text.fromInt(go(Ashes.Collection.List.length(Ashes.IO.args) + 3)))
