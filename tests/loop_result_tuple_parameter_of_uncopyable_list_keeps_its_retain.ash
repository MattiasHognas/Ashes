// expect: 3=v12 2=v11 1=v10 0=v0 1013 | 1010 | 2=v21 1=v20 9=v9 8=v8 1022 | 7=v6 1000 | 5=v31 4=v30 1032
type Sem =
    | SemVar(Int)
    | SemInt
    | SemFn(Sem, Sem)
    | SemTup(List(Sem))
    | SemRow(List(Sem), Maybe(Sem))

type Supply =
    | nextId: Int
    | currentNode: Int
    | notes: List(Str)

let fresh (supply: Supply) = (SemVar(supply.nextId), (supply with nextId = supply.nextId + 1))

// The loop returns its whole renaming parameter in a tuple. A list of (Int, Sem) has no complete
// arena copy (Sem holds a list of itself), so the tuple keeps the retain it took.
let recursive supplyRowTails (minted: List(Int)) supply (renaming: List((Int, Sem))) =
    match minted with
        | [] -> (renaming, supply)
        | head :: tail ->
            match fresh(supply) with
                | (suppliedTail, nextSupply) -> supplyRowTails(tail)(nextSupply)((head, suppliedTail) :: renaming)

// The same shape as a mutual-recursion member handed its list by a sibling.
let recursive dropUntil (entries: List((Int, Sem))) (limit: Int) =
    match entries with
        | [] -> (0, entries)
        | entry :: rest ->
            match entry with
                | (k, _) ->
                    if k == limit
                    then (k, entries)
                    else dropUntil(rest)(limit)
and refill (n: Int) (limit: Int) =
    match supplyRowTails([1, 2, 3, 4, 5, 6, 7, n])(Supply(nextId = 0, currentNode = 0, notes = []))([]) with
        | (fresh, _) -> dropUntil(fresh)(limit)

let recursive show (t: Sem) =
    match t with
        | SemVar(v) -> "v" + Ashes.Text.fromInt(v)
        | SemFn(a, b) -> "(" + show(a) + "->" + show(b) + ")"
        | _ -> "?"

let recursive showAll (xs: List((Int, Sem))) =
    match xs with
        | [] -> ""
        | (k, t) :: rest -> Ashes.Text.fromInt(k) + "=" + show(t) + " " + showAll(rest)

let recursive churn (i: Int) (acc: List(Str)) =
    if i == 0
    then Ashes.Collection.List.length(acc)
    else churn(i - 1)(Ashes.Text.fromInt(i) :: acc)

let settle (supply: Supply) (minted: List(Int)) (seed: List((Int, Sem))) =
    match supplyRowTails(minted)(supply)(seed) with
        | (renaming, nextSupply) ->
            let spent = churn(1000)([])
            in showAll(renaming) + Ashes.Text.fromInt(nextSupply.nextId + spent)

// A fresh counted value whose part seeds the loop, released right after the call.
let seeded (n: Int) =
    match ((0, SemVar(0)) :: [], "x" + Ashes.Text.fromInt(n)) with
        | (seed, _) -> seed

let hold (n: Int) =
    match supplyRowTails([1, 2])(Supply(nextId = 20 + n, currentNode = 0, notes = ["n"]))([(9, SemVar(9)), (8, SemVar(8))]) with
        | pair -> pair

let s0 = Supply(nextId = 10, currentNode = 0, notes = ["a" + Ashes.Text.fromInt(1)])

let kept = hold(0)

let found = refill(9)(7)

let later = supplyRowTails([4, 5])(Supply(nextId = 30, currentNode = 0, notes = []))([])

let spent = churn(1000)([])

Ashes.IO.print(settle(s0)([1, 2, 3])(seeded(1)) + " | " + settle(s0)([])([]) + " | " + (match kept with
    | (renaming, supply) -> showAll(renaming) + Ashes.Text.fromInt(supply.nextId + spent)) + " | " + (match found with
    | (k, rest) ->
        Ashes.Text.fromInt(k) + "=" + (match rest with
            | (_, t) :: _ -> show(t)
            | [] -> "none") + " " + Ashes.Text.fromInt(spent)) + " | " + (match later with
    | (renaming, supply) -> showAll(renaming) + Ashes.Text.fromInt(supply.nextId + spent)))
