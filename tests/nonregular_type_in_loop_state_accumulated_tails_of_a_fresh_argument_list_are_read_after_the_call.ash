// expect: 103 1000 308 5 | 112 1000 447 1320 | 102 1000 2 | 0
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

let recursive freshen (variables: List(Int)) (renaming: List((Int, Int))) (state: State) =
    match variables with
        | [] -> (state, renaming)
        | variable :: rest ->
            match fresh(state.supply) with
                | (v, nextSupply) -> freshen(rest)((variable, v) :: renaming)((state with supply = nextSupply))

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

type Entry =
    | id: Int
    | label: Str
    | from: Supply

let entry (v: Int) (supply: Supply) = Entry(id = v, label = "e" + Ashes.Text.fromInt(v), from = supply)

let label (v: Int) = "k" + Ashes.Text.fromInt(v)

type Pending =
    | Waiting(List(Int))
    | Idle

let recursive tails (variables: List(Int)) (pairs: List((Int, List(Int)))) (marks: List(Pending)) (state: State) =
    match variables with
        | [] -> (state, pairs, marks)
        | variable :: rest ->
            match fresh(state.supply) with
                | (v, nextSupply) -> tails(rest)((v, rest) :: pairs)(Waiting(rest) :: marks)((state with supply = nextSupply))

let recursive pairHeads (xs: List((Int, List(Int)))) (acc: Int) =
    match xs with
        | [] -> acc
        | (v, x :: _) :: rest -> pairHeads(rest)(acc + v + x)
        | (v, []) :: rest -> pairHeads(rest)(acc + v)

let recursive markHeads (xs: List(Pending)) (acc: Int) =
    match xs with
        | [] -> acc
        | Waiting(x :: _) :: rest -> markHeads(rest)(acc + x)
        | _ :: rest -> markHeads(rest)(acc)

let wrapped (n: Int) (state: State) =
    tails(range(n)([]))([])([])(state)

let recursive outer (rounds: Int) (state: State) (kept: List((Int, List(Int)))) (total: Int) =
    if rounds == 0
    then (state, kept, total)
    else
        match wrapped(4)(state) with
            | (next, pairs, marks) -> outer(rounds - 1)(next)(pairs)(total + pairHeads(pairs)(0) + markHeads(marks)(0))

let recursive spines (variables: List(Int)) (groups: List(List(Int))) (state: State) =
    match variables with
        | [] -> (state, groups)
        | variable :: rest ->
            match fresh(state.supply) with
                | (v, nextSupply) -> spines(rest)(rest :: groups)((state with supply = nextSupply))

let recursive heads (xs: List(List(Int))) (acc: Int) =
    match xs with
        | [] -> acc
        | (x :: _) :: rest -> heads(rest)(acc + x)
        | [] :: rest -> heads(rest)(acc)

let direct =
    match tails(range(3)([]))([])([])(start) with
        | (st, pairs, marks) ->
            match (count(churn(1000)([]))(0), st.supply) with
                | (n, sup) ->
                    Ashes.Text.fromInt(sup.nextId) + " " + Ashes.Text.fromInt(n) + " " + Ashes.Text.fromInt(pairHeads(pairs)(0)) + " " + Ashes.Text.fromInt(markHeads(marks)(0))

let rounds =
    match outer(3)(start)([])(0) with
        | (st, kept, total) ->
            match (count(churn(1000)([]))(0), st.supply) with
                | (n, sup) ->
                    Ashes.Text.fromInt(sup.nextId) + " " + Ashes.Text.fromInt(n) + " " + Ashes.Text.fromInt(pairHeads(kept)(0)) + " " + Ashes.Text.fromInt(total)

let bare =
    match spines(range(2)([]))([])(start) with
        | (st, groups) ->
            match (count(churn(1000)([]))(0), st.supply) with
                | (n, sup) ->
                    Ashes.Text.fromInt(sup.nextId) + " " + Ashes.Text.fromInt(n) + " " + Ashes.Text.fromInt(heads(groups)(0))

let none =
    match tails([])([])([])(start) with
        | (st, pairs, marks) -> Ashes.Text.fromInt(pairHeads(pairs)(0) + markHeads(marks)(0))

Ashes.IO.print(direct + " | " + rounds + " | " + bare + " | " + none)
