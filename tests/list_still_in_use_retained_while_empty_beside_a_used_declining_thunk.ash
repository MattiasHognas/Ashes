// expect: used! 0 24 48 2400000 7 1 500500
// Values that take a reference of their own to a list still in use, which may be empty and then has
// no cell to count one in: a list built onto it and matched at once, two closures over it, a
// constructor holding it, a closure returning it and a branch returning it. Over 0, 1, 2 and 100,000
// rounds, with results kept across further allocations. Beside a used declining thunk.
let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let recursive ints n acc =
    if n == 0
    then acc
    else ints(n - 1)(n :: acc)

let recursive sum xs =
    match xs with
        | [] -> 0
        | h :: r -> h + sum(r)

let consed v =
    (let xs = ints(v)([])
    in
        let ys = 7 :: xs
        in
            match ys with
                | h :: _ -> h + sum(xs)
                | [] -> 0)

let captured v =
    (let xs = ints(v)([])
    in
        (given (a) -> a + sum(xs), Some(xs), given (b) -> b + sum(xs)))

let useCaptured p =
    match p with
        | (f, Some(xs), g) -> f(0) + sum(xs) + g(0)
        | _ -> 0

let giver v =
    (let xs = ints(v)([])
    in
        given (c) ->
            if c > 0
            then xs
            else 1 :: xs)

let recursive loop n acc =
    if n == 0
    then acc
    else
        let give = giver(0)
        in
            loop(n - 1)(acc + consed(0) + consed(1) + useCaptured(captured(0)) + useCaptured(captured(2)) + sum(give(1)) + sum(give(0)) - 1)

let keptConsed = consed(0)

let keptGiver = giver(0)

let rounds =
    Ashes.Text.fromInt(loop(0)(0)) + " " + Ashes.Text.fromInt(loop(1)(0)) + " " + Ashes.Text.fromInt(loop(2)(0)) + " " + Ashes.Text.fromInt(loop(100000)(0))

let noise = ints(1000)([])

Ashes.IO.print(usedThunk(0) + " " + rounds + " " + Ashes.Text.fromInt(keptConsed) + " " + Ashes.Text.fromInt(sum(keptGiver(1)) + sum(keptGiver(0))) + " " + Ashes.Text.fromInt(sum(noise)))
