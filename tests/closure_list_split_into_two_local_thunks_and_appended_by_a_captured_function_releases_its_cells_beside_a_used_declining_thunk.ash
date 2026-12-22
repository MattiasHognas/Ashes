// expect: used! 506500 9 3893
// A recursive map over a list of closures splits it into two local thunks and appends their
// results through a function its closure captured, called with no signal of its result's
// ownership: the appended list goes on as it is instead of a retained copy, and each call's cells
// are released, over 1,000 calls and a list kept across further allocations.
// Beside a used declining thunk.
let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let recursive plLength xs =
    match xs with
        | [] -> 0
        | _h :: t -> 1 + plLength(t)

let recursive plTake xs n =
    if n <= 0
    then []
    else
        match xs with
            | [] -> []
            | h :: t -> h :: plTake(t)(n - 1)

let recursive plDrop xs n =
    if n <= 0
    then xs
    else
        match xs with
            | [] -> []
            | _h :: t -> plDrop(t)(n - 1)

let recursive plAppend xs ys =
    match xs with
        | [] -> ys
        | h :: t -> h :: plAppend(t)(ys)

let recursive plSeqMap f xs =
    match xs with
        | [] -> []
        | h :: t -> f(h) :: plSeqMap(f)(t)

let recursive mapG f xs =
    match xs with
        | [] -> []
        | h :: [] -> f(h) :: []
        | _ ->
            let half = plLength(xs) / 2
            in
                let l =
                    given (_u) ->
                        half
                        |> plTake(xs)
                        |> mapG(f)
                in
                    let r =
                        given (_u) ->
                            half
                            |> plDrop(xs)
                            |> mapG(f)
                    in
                        match (l(0), r(0)) with
                            | (leftRes, rightRes) -> plAppend(leftRes)(rightRes)

let recursive applyAll gs =
    match gs with
        | [] -> 0
        | g :: rest -> g(1) + applyAll(rest)

let adders n =
    mapG(given (x) ->
        given (y) -> x + y)([1, 2, n])

let recursive churn n acc =
    if n == 0
    then acc
    else churn(n - 1)(acc + Ashes.Text.byteLength("c" + Ashes.Text.fromInt(n)))

let recursive loop n acc =
    if n == 0
    then acc
    else
        loop(n - 1)(acc + applyAll(adders(n)))

let kept = adders(3)

let total = loop(1000)(0)

let churned = churn(1000)(0)

Ashes.IO.print(usedThunk(Unit) + " " + Ashes.Text.fromInt(total) + " " + Ashes.Text.fromInt(applyAll(kept)) + " " + Ashes.Text.fromInt(churned))
