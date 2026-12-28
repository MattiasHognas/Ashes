// expect: 100 1000 0 none 0 | 102 1000 44 k101 46 | 400 1000 6600 k399 6900 | 101 1000 104 4 | 400 1000 76050 1200 | 106 1000 17 36 | 400 1000 17 1800
type Nest(a) =
    | L(a)
    | N(Nest(List(a)))

type Supply =
    | nextId: Int
    | notes: List(Str)

type State =
    | supply: Supply
    | k: Maybe(Nest(Int))
    | l: Str

let fresh : Supply -> (Int, Supply) =
    given (supply) -> (supply.nextId, (supply with nextId = supply.nextId + 1))

let recursive churn (n: Int) (acc: List(Str)) =
    if n == 0
    then acc
    else churn(n - 1)("c" + Ashes.Text.fromInt(n) :: acc)

let recursive count (xs: List(Str)) (n: Int) =
    match xs with
        | [] -> n
        | _ :: rest -> count(rest)(n + 1)

let recursive range (n: Int) (acc: List(Int)) =
    if n == 0
    then acc
    else range(n - 1)(n :: acc)

let firstOr (xs: List(Str)) =
    match xs with
        | x :: _ -> x
        | [] -> "none"

let start = State(supply = Supply(nextId = 100, notes = ["n" + "1"]), k = Some(N(L([7]))), l = "l" + "x")

let label (v: Int) = "k" + Ashes.Text.fromInt(v)

let labelsOf (v: Int) (supply: Supply) = [label(v), label(v + 1), firstOr(supply.notes) + "x"]

let recursive lists (variables: List(Int)) (groups: List(List(Str))) (names: List(Str)) (pairs: List((Str, List(Str)))) (state: State) =
    match variables with
        | [] -> (state, groups, names, pairs)
        | variable :: rest ->
            match fresh(state.supply) with
                | (v, nextSupply) ->
                    let more = labelsOf(v)(nextSupply)
                    in
                        let name = label(v)
                        in
                            let next = more :: groups
                            in
                                let used = count(name :: more)(0) + count(more)(0)
                                in lists(rest)([name, label(used), name] :: (name :: more) :: next)(name :: names)((name, more) :: (label(v), label(v) :: more) :: pairs)((state with supply = nextSupply))

let recursive total (xs: List(List(Str))) (acc: Int) =
    match xs with
        | [] -> acc
        | g :: rest ->
            total(rest)(acc + count(g)(0) + Ashes.Text.length(firstOr(g)))

let recursive pairTotal (xs: List((Str, List(Str)))) (acc: Int) =
    match xs with
        | [] -> acc
        | (s, g) :: rest ->
            pairTotal(rest)(acc + Ashes.Text.length(s) + count(g)(0) + Ashes.Text.length(firstOr(g)))

type Pending =
    | Waiting(List(Str))
    | Idle

let recursive marks (variables: List(Int)) (pairs: List((Int, List(Str)))) (waiting: List(Pending)) (state: State) =
    match variables with
        | [] -> (state, pairs, waiting)
        | variable :: rest ->
            match fresh(state.supply) with
                | (v, nextSupply) ->
                    let more = labelsOf(v)(nextSupply)
                    in marks(rest)((v, more) :: pairs)(Waiting(more) :: waiting)((state with supply = nextSupply))

let recursive markedTotal (xs: List((Int, List(Str)))) (acc: Int) =
    match xs with
        | [] -> acc
        | (v, g) :: rest ->
            markedTotal(rest)(acc + v + Ashes.Text.length(firstOr(g)))

let recursive markTotal (xs: List(Pending)) (acc: Int) =
    match xs with
        | [] -> acc
        | Waiting(g) :: rest ->
            markTotal(rest)(acc + Ashes.Text.length(firstOr(g)))
        | Idle :: rest -> markTotal(rest)(acc)

let recursive picked (variables: List(Int)) (groups: List(List(Str))) (state: State) =
    match variables with
        | [] -> (state, groups)
        | variable :: rest ->
            match fresh(state.supply) with
                | (v, nextSupply) ->
                    let more = labelsOf(v)(nextSupply)
                    in
                        if v == v / 2 * 2
                        then picked(rest)(more :: groups)((state with supply = nextSupply))
                        else picked(rest)([firstOr(more)] :: groups)((state with supply = nextSupply))

let wrapped (n: Int) (state: State) =
    picked(range(n)([]))([])(state)

let recursive outer (rounds: Int) (state: State) (groups: List(List(Str))) (acc: Int) =
    if rounds == 0
    then (state, groups, acc)
    else
        match wrapped(3)(state) with
            | (next, more) -> outer(rounds - 1)(next)(more)(acc + total(more)(0))

let summary (state: State) =
    match (count(churn(1000)([]))(0), state.supply) with
        | (n, supply) -> Ashes.Text.fromInt(supply.nextId) + " " + Ashes.Text.fromInt(n)

let mixed (n: Int) =
    match lists(range(n)([]))([])([])([])(start) with
        | (state, groups, names, pairs) ->
            summary(state) + " " + Ashes.Text.fromInt(total(groups)(0)) + " " + firstOr(names) + " " + Ashes.Text.fromInt(pairTotal(pairs)(0))

let marked (n: Int) =
    match marks(range(n)([]))([])([])(start) with
        | (state, pairs, waiting) ->
            summary(state) + " " + Ashes.Text.fromInt(markedTotal(pairs)(0)) + " " + Ashes.Text.fromInt(markTotal(waiting)(0))

let nested (n: Int) =
    match outer(n)(start)([])(0) with
        | (state, groups, acc) ->
            summary(state) + " " + Ashes.Text.fromInt(total(groups)(0)) + " " + Ashes.Text.fromInt(acc)

Ashes.IO.print(mixed(0) + " | " + mixed(2) + " | " + mixed(300) + " | " + marked(1) + " | " + marked(300) + " | " + nested(2) + " | " + nested(100))
