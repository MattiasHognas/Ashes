// expect: used! 21 42 66 21021 3 675000 | 21 42 66 21021 3 675000 1000
// Each closure owns the one before it and a second one: directly, in a list, inside a constructor
// beside a string. Letting go of the last one releases the whole chain in a loop, 1,000,000 links as
// well, without a stack frame per link. Chains of 0, 1, 2 and 1,000 links are applied through, and
// 100,000 short ones are kept in a list, read twice after 1,000 further allocations.
// Beside a used declining thunk: the thunk is only called, never stored.
type Holder =
    | Holder(Int -> Int, Str)

let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let recursive churn n acc =
    if n == 0
    then acc
    else churn(n - 1)("c" + Ashes.Text.fromInt(n) :: acc)

let recursive build (i: Int) acc =
    if i <= 0
    then acc
    else build(i - 1)(i :: acc)

let same x = x

let mk (n: Int) =
    (let xs = build(n)([])
    in
        given (x: Int) -> x + Ashes.Collection.List.length(xs))

let two fs x =
    match fs with
        | f :: g :: _ -> f(x) + g(x)
        | _ -> 0

let openHolder h x =
    match h with
        | Holder(f, _) -> f(x)

let recursive plain (i: Int) (f: Int -> Int) =
    if i <= 0
    then f
    else
        let next =
            i % 3 + 1
            |> mk
            |> same
        in
            plain(i - 1)(given (x: Int) ->
                if x < 0
                then i
                else f(x) + next(x))

let recursive listed (i: Int) (f: Int -> Int) =
    if i <= 0
    then f
    else
        let next =
            i % 3 + 1
            |> mk
            |> same
        in
            let fs = [f, next]
            in
                listed(i - 1)(given (x: Int) ->
                    if x < 0
                    then i
                    else two(fs)(x))

let recursive held (i: Int) (h: Holder) =
    if i <= 0
    then h
    else
        let next =
            i % 3 + 1
            |> mk
            |> same
        in
            "h" + Ashes.Text.fromInt(i % 7)
            |> Holder(given (x: Int) ->
                if x < 0
                then i
                else openHolder(h)(x) + next(x))
            |> held(i - 1)

let measure (n: Int) (x: Int) =
    plain(n)(1
    |> mk
    |> same)(x) + listed(n)(2
    |> mk
    |> same)(x) + openHolder("h"
    |> Holder(3
    |> mk
    |> same)
    |> held(n))(x)

let recursive keep (i: Int) acc =
    if i <= 0
    then acc
    else
        keep(i - 1)(plain(i % 4)(1
        |> mk
        |> same) :: acc)

let recursive total fs (acc: Int) =
    match fs with
        | [] -> acc
        | f :: rest -> total(rest)(acc + f(1))

let kept = keep(100000)([])

let noise =
    []
    |> churn(1000)
    |> Ashes.Collection.List.length

let show u =
    Ashes.Text.fromInt(measure(0)(5)) + " " + Ashes.Text.fromInt(measure(1)(5)) + " " + Ashes.Text.fromInt(measure(2)(5)) + " " + Ashes.Text.fromInt(measure(1000)(5)) + " " + Ashes.Text.fromInt(measure(1000000)(-1)) + " " + Ashes.Text.fromInt(total(kept)(0))

Ashes.IO.print(usedThunk(0) + " " + show(Unit) + " | " + show(Unit) + " " + Ashes.Text.fromInt(noise))
