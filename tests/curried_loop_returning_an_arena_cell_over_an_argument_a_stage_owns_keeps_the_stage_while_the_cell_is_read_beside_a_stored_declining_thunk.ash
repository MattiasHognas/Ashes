// expect: used!200,200,100,100,101,201,203,0,1000;6,4,3,7,8,16,16,2,1000;9,6,5,8,6,16,16,4,1000;9,6,5,100006,6,16,16,200000,1000;5
// A type holds a closure of a kind that is never counted, so its constructors stay in the arena. A
// curried loop returns such a constructor over a list argument, which the stage holding that
// argument owns a copy of: the caller reads the cell at once, stores it in a list, returns it on,
// puts it into a pair and a record, applies one stage twice, captures a stage in another closure,
// and calls the loop in every round of a loop of its own. Loops of 0, 1, 2 and 100,000 rounds, read
// after 1,000 further allocations.
let thunk f x =
    given (_u) -> f(x)

// The thunk's closures are kept in a list that is read later: its label is held by data, so it
// declines every function type it may be.
let storedThunks =
    [thunk(given (s: Str) -> s + "!")("used"), thunk(given (s: Str) -> s + "?")("kept")]

let usedThunk =
    match storedThunks with
        | t :: _ -> t
        | [] ->
            thunk(given (s: Str) -> s + "?")("none")

type H =
    | Cell(List(Str))
    | Fn(Int -> Int)

type Box =
    | Box(H, Str)

let num (n: Int) = Ashes.Text.fromInt(n)

let recursive churn n acc =
    match n with
        | 0 -> acc
        | _ -> churn(n - 1)(num(n) :: acc)

let shared = churn(5)([])

let recursive total xs (acc: Int) =
    match xs with
        | [] -> acc
        | x :: rest -> total(rest)(acc + Ashes.Text.length(x))

let whole h =
    match h with
        | Cell(js) -> total(js)(0)
        | Fn(f) -> f(100)

let recursive sumAll hs (acc: Int) =
    match hs with
        | [] -> acc
        | h :: rest -> sumAll(rest)(acc + whole(h))

let recursive latest i n prev last =
    if i == n
    then last
    else
        let more = shared
        in latest(i + 1)(n)(more)(Cell(prev))

let recursive same i n prev last =
    if i == n
    then last
    else same(i + 1)(n)(prev)(Cell(prev))

let handedOn (n: Int) =
    latest(0)(n)(churn(3)([]))(Fn(given (x) -> x))

let recursive everyRound i (acc: Int) =
    if i == 0
    then acc
    else
        everyRound(i - 1)(acc + whole(same(0)(1)(churn(2)([]))(Fn(given (x) -> x))))

let row (n: Int) =
    (let atOnce =
        whole(latest(0)(n)(churn(2)([]))(Fn(given (x) -> x))) + whole(same(0)(n)(churn(4)([]))(Fn(given (x) -> x)))
    in
        let stored =
            [latest(0)(n)(churn(3)([]))(Fn(given (x) -> x)), same(0)(n)(churn(1)([]))(Fn(given (x) -> x))]
        in
            let pair =
                (same(0)(n)(churn(6)([]))(Fn(given (x) -> x)), n)
            in
                let box =
                    Box(latest(0)(n)(churn(7)([]))(Fn(given (x) -> x)))("t")
                in
                    let part =
                        []
                        |> churn(8)
                        |> same(0)(n)
                    in
                        let run =
                            given (k) ->
                                Fn(given (x) -> x + k)
                                |> part
                                |> whole
                        in
                            let noise = churn(1000)([])
                            in
                                let paired =
                                    match pair with
                                        | (h, k) -> whole(h) + k
                                in
                                    let boxed =
                                        match box with
                                            | Box(h, t) -> whole(h) + Ashes.Text.length(t)
                                    in
                                        num(atOnce) + "," + num(sumAll(stored)(0)) + "," + num(n
                                        |> handedOn
                                        |> whole) + "," + num(paired) + "," + num(boxed) + "," + num(whole(part(Fn(given (x) -> x))) + whole(part(Fn(given (x) -> x + 1)))) + "," + num(run(1) + run(2)) + "," + num(everyRound(n)(0)) + "," + num(Ashes.Collection.List.length(noise)))

Ashes.IO.print(usedThunk(0) + row(0) + ";" + row(1) + ";" + row(2) + ";" + row(100000) + ";" + num(total(shared)(0)))
