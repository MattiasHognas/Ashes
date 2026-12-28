// expect: used! 1,2,3;1,2,3#1000#1,2,3;1,2,3|1,2,3;1,2,3#1000#1,2,3;1,2,3|kept#1000#kept|1,2,3;y:1,2#1000#1,2,3;y:1,2|2,3;2,3#1000#2,3;2,3|6;5#1000#6;5|end;1,2,3;1,2,3#1000#end;1,2,3;1,2,3|1;1,2;1,2,3;1,2;1#1000#1;1,2;1,2,3;1,2;1|1;1,2;1,2,3#1000#1;1,2;1,2,3|48000
// A loop has several exits answering its counted accumulator, some of them behind a let: under one
// and two lets, in a match on the let's value, in a cell put onto the accumulator, and several in
// one body. An exit behind a let took no reference to the accumulator while the others did, and
// the return released the accumulator the caller had just been answered (a crash). The loops start
// at an exit, one step before it and further away, and run many times.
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

let weight a =
    match a with
        | Name(s) -> Ashes.Text.byteLength(s)
        | Jobs(js) -> Ashes.Collection.List.length(js)
        | Two(s, js) -> Ashes.Collection.List.length(js)
        | Fn(f) -> f(0)

let recursive total xs acc =
    match xs with
        | [] -> acc
        | x :: rest -> total(rest)(acc + weight(x))

let show a =
    match a with
        | Name(s) -> s
        | Jobs(js) -> Ashes.Text.join(",")(js)
        | Two(s, js) -> s + ":" + Ashes.Text.join(",")(js)
        | Fn(f) ->
            1
            |> f
            |> Ashes.Text.fromInt

let showAll xs =
    xs
    |> Ashes.Collection.List.map(show)
    |> Ashes.Text.join(";")

let recursive underLet i n acc =
    if i == n
    then acc
    else
        let z =
            []
            |> churn(3)
            |> Jobs
        in
            if i > 5
            then acc
            else underLet(i + 1)(n)(z :: acc)

let recursive underTwoLets i n acc =
    if i == n
    then acc
    else
        let z =
            []
            |> churn(3)
            |> Jobs
        in
            let y =
                []
                |> churn(2)
                |> Two("y")
            in
                if i > 5
                then acc
                else underTwoLets(i + 1)(n)(z :: y :: acc)

let recursive underMatch i n acc =
    if i == n
    then acc
    else
        let z =
            []
            |> churn(3)
            |> Jobs
        in
            match z with
                | Jobs(_ :: rest) ->
                    if i > 5
                    then acc
                    else underMatch(i + 1)(n)(Jobs(rest) :: acc)
                | _ -> acc

let recursive underList i n acc =
    if i == n
    then acc
    else
        let k = churn(3)([])
        in
            if Ashes.Collection.List.length(k) + i > 8
            then acc
            else
                underList(i + 1)(n)(Fn(given (x) -> x + i) :: acc)

let recursive inCell i n acc =
    if i == n
    then acc
    else
        let z =
            []
            |> churn(3)
            |> Jobs
        in
            if i > 5
            then Name("end") :: z :: acc
            else inCell(i + 1)(n)(z :: acc)

let recursive manyExits i n acc =
    if i == n
    then acc
    else
        let z =
            []
            |> churn(1 + i % 3)
            |> Jobs
        in
            match z with
                | Jobs(_ :: _ :: _ :: _) ->
                    if i > 6
                    then acc
                    else
                        let y =
                            []
                            |> churn(2)
                            |> Jobs
                        in
                            if i == 5
                            then y :: acc
                            else manyExits(i + 1)(n)(y :: z :: acc)
                | Jobs(_ :: _) ->
                    if i > 3
                    then acc
                    else manyExits(i + 1)(n)(z :: acc)
                | _ -> acc

let afterBurn xs =
    (let noise = churn(1000)([])
    in
        showAll(xs) + "#" + Ashes.Text.fromInt(Ashes.Collection.List.length(noise)) + "#" + showAll(xs))

let recursive many i sum =
    if i == 0
    then sum
    else
        many(i - 1)(sum + total(underLet(0)(9)([]))(0) + total(manyExits(i % 4)(9)([]))(0))

Ashes.IO.print(usedThunk(Unit) + " " + afterBurn(underLet(0)(2)([])) + "|" + afterBurn(underLet(4)(9)([])) + "|" + afterBurn(underLet(6)(9)([Name("kept")])) + "|" + afterBurn(underTwoLets(5)(9)([])) + "|" + afterBurn(underMatch(4)(9)([])) + "|" + afterBurn(underList(4)(9)([])) + "|" + afterBurn(inCell(5)(9)([])) + "|" + afterBurn(manyExits(0)(9)([])) + "|" + afterBurn(manyExits(2)(9)([])) + "|" + Ashes.Text.fromInt(many(2000)(0)))
