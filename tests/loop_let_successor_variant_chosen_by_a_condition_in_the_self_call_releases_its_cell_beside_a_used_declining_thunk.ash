// expect: used! 1003:6 1004:8 1004:8 1005:10 1026:26
// A successor let handed to the next iteration on all but every fiftieth iteration, which hands
// a fresh value instead (`loop(n - 1)(if n % 50 == 0 then Full(["r"]) else next)`), over 0, 1, 2, 3
// and 100,000 iterations: the let's cell is released on both ways out.
type Box(a) =
    | Empty
    | Full(a)

let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let shownThunk = Ashes.IO.write(usedThunk(0) + " ")

let recursive churn n acc =
    if n == 0
    then acc
    else churn(n - 1)("c" + Ashes.Text.fromInt(n) :: acc)

let recursive join xs acc =
    match xs with
        | [] -> acc
        | x :: rest -> join(rest)(acc + x)

let recursive loop n last =
    if n == 0
    then last
    else
        let next =
            match last with
                | Empty -> Empty
                | Full(xs) ->
                    match xs with
                        | [] -> Full(["z"])
                        | h :: t ->
                            if n % 2 == 0
                            then Full(h :: t)
                            else Full(h :: xs)
        in
            loop(n - 1)(if n % 50 == 0
            then Full(["r"])
            else next)

let run k =
    (let r =
        []
        |> churn(3)
        |> Full
        |> loop(k)
    in
        let junk = churn(1000)([])
        in
            match r with
                | Empty -> "empty"
                | Full(xs) ->
                    Ashes.Text.fromInt(Ashes.Collection.List.length(xs) + Ashes.Collection.List.length(junk)) + ":" + Ashes.Text.fromInt(""
                    |> join(xs)
                    |> Ashes.Text.byteLength))

Ashes.IO.print(run(0) + " " + run(1) + " " + run(2) + " " + run(3) + " " + run(100000))
