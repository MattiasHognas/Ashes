// expect: used! 0#1000,0#1000,0#1000/0#10000#10000#1000/0#10000#10000#1000/100/0#1000@0|1#1000,5#1000,1#1000/1#10005#10001#1000/1#10005#10001#1000/101/1#1000@1|2#1000,10#1000,2#1000/2#100010#10002#1000/2#100010#10002#1000/101/2#1000@2|7#1000,35#1000,7#1000/7#100035#10007#1000/7#100035#10007#1000/101/7#1000@7|100000#1000,500000#1000,488895#1000/100000#1000500000#1000488895#1000/100000#1000500000#1000488895#1000/101/488895#1000@100000#1000
// A loop conses onto its accumulator a cell of a type with a function constructor, built over one
// new list cell on top of a list the loop keeps. The value shares the kept list, so no arena copy
// may take it, and the accumulator, an arena list, owns nothing: the reference each iteration
// took had no owner and stayed for the rest of the program. The loop now keeps those references
// on a list of its own and hands it to the caller with the accumulator; the caller releases it
// once its own result no longer reaches the accumulator, or hands it on. Called by name, through
// a function value, through a function returning the loop's result as it is, with the result
// discarded, matched for its shape only, and stored in a tuple, in loops of zero, one, two and
// many iterations; every list is read after a thousand further allocations.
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

let recursive loopFresh i n big acc =
    if i == n
    then acc
    else
        loopFresh(i + 1)(n)(big)(Jobs(push("q")(big)) :: acc)

let recursive loopCall i n big acc =
    if i == n
    then acc
    else
        loopCall(i + 1)(n)(big)(keep(big
        |> push("q")
        |> Jobs) :: acc)

let recursive loopMixed i n big acc =
    if i == n
    then acc
    else
        if i % 3 == 0
        then
            loopMixed(i + 1)(n)(big)(Fn(given (x) -> x + i) :: acc)
        else
            loopMixed(i + 1)(n)(big)(Jobs(push(Ashes.Text.fromInt(i))(big)) :: acc)

let pickLoop k =
    match k % 3 with
        | 0 -> loopFresh
        | 1 -> loopCall
        | _ -> loopMixed

let forwarded k n big = pickLoop(k)(0)(n)(big)([])

let afterJunk xs =
    (let junk = burn(1000)([])
    in
        Ashes.Text.fromInt(total(xs)(0)) + "#" + Ashes.Text.fromInt(Ashes.Collection.List.length(junk)))

let named n big =
    afterJunk(loopFresh(0)(n)(big)([])) + "," + afterJunk(loopCall(0)(n)(big)([])) + "," + afterJunk(loopMixed(0)(n)(big)([]))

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

let discarded n big =
    (let unused = loopFresh(0)(n)(big)([])
    in
        []
        |> burn(10)
        |> Ashes.Collection.List.length)

let shapeOnly n big =
    match loopCall(0)(n)(big)([]) with
        | [] -> 0
        | _ -> 1

let stored n big = (loopMixed(0)(n)(big)([]), n)

let readStored n big =
    match stored(n)(big) with
        | (xs, count) -> afterJunk(xs) + "@" + Ashes.Text.fromInt(count)

let row n =
    (let big = churn(n)([])
    in
        named(n)(big) + "/" + unnamed(0)(n)(big) + unnamed(1)(n)(big) + unnamed(2)(n)(big) + "/" + throughForwarder(0)(n)(big) + throughForwarder(1)(n)(big) + throughForwarder(2)(n)(big) + "/" + Ashes.Text.fromInt(discarded(n)(big)) + Ashes.Text.fromInt(shapeOnly(n)(big)) + "/" + readStored(n)(big))

let rows = [row(0), row(1), row(2), row(7), row(100000)]

let junk = burn(1000)([])

Ashes.IO.print(usedThunk(Unit) + " " + Ashes.Text.join("|")(rows) + "#" + Ashes.Text.fromInt(Ashes.Collection.List.length(junk)))
