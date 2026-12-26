// expect: 1500 1441 1000 used!
// A loop whose state is a tuple of two lists: one rebuilt by a call, the other consed onto. The
// successor tuple is built on the reference-counted heap, its cons element in the arena and
// copied; the retain the arena cell took of its tail is released behind the copy.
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

let recursive sum xs total =
    match xs with
        | [] -> total
        | x :: rest -> sum(rest)(total + Ashes.Text.byteLength(x))

let recursive sumInts xs total =
    match xs with
        | [] -> total
        | x :: rest -> sumInts(rest)(total + x)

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
                | w :: rest -> drive(rest)((bump(Ashes.Text.byteLength(w) + 30)(xs), w :: acc))

let run n =
    match drive(mk(n)([]))(([], [])) with
        | (xs, acc) ->
            let c = churn(1000)([])
            in
                Ashes.Text.fromInt(sum(xs)(0)) + " " + Ashes.Text.fromInt(sum(acc)(0)) + " " + Ashes.Text.fromInt(c)

Ashes.IO.print(run(500) + " " + usedThunk(0))
