// expect: used! 0#1000,0#1000,0#1000,0#1000,0#1000,0#1000/0#10000#10000#10000#10000#10000#10000#10000#10000#10000#10000#10000#1000|1#1000,5#1000,2#1000,2#1000,2#1000,1#1000/1#10001#10005#10005#10002#10002#10002#10002#10002#10002#10001#10001#1000|1#1000,10#1000,4#1000,4#1000,3#1000,2#1000/1#10001#100010#100010#10004#10004#10004#10004#10003#10003#10002#10002#1000|4#1000,35#1000,13#1000,13#1000,10#1000,6#1000/4#10004#100035#100035#100013#100013#100013#100013#100010#100010#10006#10006#1000|50000#1000,500000#1000,241270#1000,241270#1000,170636#1000,85715#1000/50000#100050000#1000500000#1000500000#1000241270#1000241270#1000241270#1000241270#1000170636#1000170636#100085715#100085715#1000#1000
// A loop conses onto its accumulator a cell of a type with a function constructor that shares a
// list the loop keeps, reaching the accumulator by another way than as a fresh argument: bound by
// a let and kept on one branch only, bound by a let through a call, handed over by a function and
// consed by name or where the call stands, as one arm of a join, and built again from the parts of
// a handed-over cell. No arena copy may take a shared value, so each of these left its reference
// to nobody. The loop keeps them on a list of its own and hands it to the caller with the
// accumulator. Called by name, through a function value and through a function returning the
// loop's result as it is, in loops of zero, one, two and many iterations; every list is read
// after a thousand further allocations.
// Beside a used declining thunk.
let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

type R =
    | Name(Str)
    | Jobs(List(Str))
    | Two(Str, List(Str))
    | Fn(Int -> Int)

let recursive churn n acc =
    match n with
        | 0 -> acc
        | _ -> churn(n - 1)(Ashes.Text.fromInt(n) :: acc)

let recursive burn n acc =
    if n == 0
    then acc
    else burn(n - 1)(Ashes.Text.fromInt(n) :: acc)

let push x xs = x :: xs

let mk =
    given (v) ->
        let names = churn(5 + v)([])
        in
            match v % 5 with
                | 0 -> Name(Ashes.Text.fromInt(v) + "n")
                | 2 ->
                    names
                    |> Ashes.Collection.List.reverse
                    |> Jobs
                | 4 ->
                    Fn(given (x) -> x + v)
                | _ ->
                    names
                    |> Ashes.Collection.List.reverse
                    |> Two(Ashes.Text.fromInt(v) + "t")

let weight a =
    match a with
        | Name(s) -> Ashes.Text.byteLength(s)
        | Jobs(js) -> Ashes.Collection.List.length(js)
        | Two(s, js) -> Ashes.Text.byteLength(s) + Ashes.Collection.List.length(js)
        | Fn(f) -> f(0)

let captureInResult n =
    Fn(given (x) ->
        x + weight(mk(n)))

let app f = f(0)

let viaCapture n =
    (let r = mk(n)
    in
        let f =
            given (v) -> r
        in app(f))

let same r =
    app(given (u) -> r)

let keep r =
    match r with
        | Jobs(js) -> Two("kept")(js)
        | other -> other

let firstOf r =
    match r with
        | Jobs(h :: _) -> h
        | Two(s, h :: _) -> s + h
        | Fn(f) ->
            1
            |> f
            |> Ashes.Text.fromInt
        | _ -> "-"

let recursive total xs acc =
    match xs with
        | [] -> acc
        | x :: rest ->
            total(rest)(acc + Ashes.Text.byteLength(firstOf(x)))

let share big n =
    if n % 7 == 6
    then
        Fn(given (x) -> x + n)
    else
        big
        |> push("q")
        |> Two("s")

let recursive loopLetFresh i n big acc =
    if i == n
    then acc
    else
        let z =
            big
            |> push("q")
            |> Jobs
        in
            if i % 2 == 0
            then loopLetFresh(i + 1)(n)(big)(z :: acc)
            else loopLetFresh(i + 1)(n)(big)(acc)

let recursive loopLetKeep i n big acc =
    if i == n
    then acc
    else
        let w =
            big
            |> push("q")
            |> Jobs
            |> keep
        in loopLetKeep(i + 1)(n)(big)(w :: acc)

let recursive loopHand i n big acc =
    if i == n
    then acc
    else
        let x = share(big)(i)
        in loopHand(i + 1)(n)(big)(x :: acc)

let recursive loopHandInline i n big acc =
    if i == n
    then acc
    else loopHandInline(i + 1)(n)(big)(share(big)(i) :: acc)

let recursive loopJoin i n big acc =
    if i == n
    then acc
    else
        loopJoin(i + 1)(n)(big)((if i % 2 == 0
        then share(big)(i)
        else Name("n")) :: acc)

let recursive loopPart i n big acc =
    if i == n
    then acc
    else
        let x = share(big)(i)
        in
            match x with
                | Two(s, js) ->
                    let z = Jobs(s :: js)
                    in loopPart(i + 1)(n)(big)(z :: acc)
                | _ -> loopPart(i + 1)(n)(big)(acc)

let pickLoop k =
    match k % 6 with
        | 0 -> loopLetFresh
        | 1 -> loopLetKeep
        | 2 -> loopHand
        | 3 -> loopHandInline
        | 4 -> loopJoin
        | _ -> loopPart

let forwarded k n big = pickLoop(k)(0)(n)(big)([])

let afterJunk xs =
    (let junk = burn(1000)([])
    in
        Ashes.Text.fromInt(total(xs)(0)) + "#" + Ashes.Text.fromInt(Ashes.Collection.List.length(junk)))

let named n big =
    afterJunk(loopLetFresh(0)(n)(big)([])) + "," + afterJunk(loopLetKeep(0)(n)(big)([])) + "," + afterJunk(loopHand(0)(n)(big)([])) + "," + afterJunk(loopHandInline(0)(n)(big)([])) + "," + afterJunk(loopJoin(0)(n)(big)([])) + "," + afterJunk(loopPart(0)(n)(big)([]))

let unnamed k n big =
    (let f = pickLoop(k)
    in
        []
        |> f(0)(n)(big)
        |> afterJunk)

let throughForwarder k n big =
    big
    |> forwarded(k)(n)
    |> afterJunk

let recursive each k n big acc =
    if k == 6
    then acc
    else each(k + 1)(n)(big)(acc + unnamed(k)(n)(big) + throughForwarder(k)(n)(big))

let row n =
    (let big = churn(n)([])
    in named(n)(big) + "/" + each(0)(n)(big)(""))

let rows = [row(0), row(1), row(2), row(7), row(100000)]

let junk = burn(1000)([])

Ashes.IO.print(usedThunk(Unit) + " " + Ashes.Text.join("|")(rows) + "#" + Ashes.Text.fromInt(Ashes.Collection.List.length(junk)))
