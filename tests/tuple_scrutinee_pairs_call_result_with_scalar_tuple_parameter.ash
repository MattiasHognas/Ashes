// expect: 25180
// A match on a tuple of a call's result and a (Bool, Bool) parameter, for every element of a list, ten times over; the parameter tuples are released with their list, read after 1,000 further allocations.
type Shape =
    | Refilled
    | Walked
    | HandedOn
    | Choice
    | Other

let resolveWalk (walk: (Bool, Bool, Bool)) =
    match walk with
        | (true, true, _push) -> Refilled
        | (true, false, _push) -> Walked
        | (_walk, true, _push) -> HandedOn
        | _ -> Other

let resolveConsedTail (consedTail: (Bool, Bool)) (walk: (Bool, Bool, Bool)) =
    match (resolveWalk(walk), consedTail) with
        | (Other, (true, true)) -> Choice
        | (shape, _consedTail) -> shape

let recursive resolveAll (consedTails: List((Bool, Bool))) (walks: List((Bool, Bool, Bool))) =
    match (consedTails, walks) with
        | (consedTail :: restConsed, walk :: restWalks) -> resolveConsedTail(consedTail)(walk) :: resolveAll(restConsed)(restWalks)
        | _ -> []

let recursive pairsOf (n: Int) (acc: List((Bool, Bool))) =
    if n == 0
    then acc
    else pairsOf(n - 1)((n % 2 == 0, n % 3 != 0) :: acc)

let recursive walksOf (n: Int) (acc: List((Bool, Bool, Bool))) =
    if n == 0
    then acc
    else walksOf(n - 1)((n % 5 == 0, n % 7 == 0, n % 2 == 1) :: acc)

let recursive count (shapes: List(Shape)) (n: Int) =
    match shapes with
        | [] -> n
        | Other :: rest -> count(rest)(n + 1)
        | Choice :: rest -> count(rest)(n + 100)
        | _ :: rest -> count(rest)(n + 10)

let recursive churn (n: Int) (acc: List(Str)) =
    if n == 0
    then acc
    else churn(n - 1)("c" + Ashes.Text.fromInt(n) :: acc)

let recursive run (n: Int) (total: Int) =
    if n == 0
    then total
    else
        let shapes =
            []
            |> walksOf(60)
            |> resolveAll(pairsOf(60)([]))
        in
            let junk =
                []
                |> churn(1000)
                |> Ashes.Collection.List.length
            in run(n - 1)(total + junk + count(shapes)(0))

0
|> run(10)
|> Ashes.Text.fromInt
|> Ashes.IO.print
