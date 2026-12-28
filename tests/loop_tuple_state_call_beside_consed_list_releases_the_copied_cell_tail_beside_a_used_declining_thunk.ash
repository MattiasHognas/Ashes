// expect: 1214 125250 1000 used!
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

let recursive drive i state =
    match state with
        | (xs, acc) ->
            if i == 0
            then (xs, acc)
            else drive(i - 1)((bump(i % 37)(xs), i :: acc))

let run n =
    match drive(n)(([], [])) with
        | (xs, acc) ->
            let c = churn(1000)([])
            in
                Ashes.Text.fromInt(sum(xs)(0)) + " " + Ashes.Text.fromInt(sumInts(acc)(0)) + " " + Ashes.Text.fromInt(c)

Ashes.IO.print(run(500) + " " + usedThunk(0))
