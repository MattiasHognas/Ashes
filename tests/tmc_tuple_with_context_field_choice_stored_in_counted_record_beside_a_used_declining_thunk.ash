// expect: used! 10
// The same program beside a used declining helper, called once, its result printed first.
type Ty =
    | TInt
    | TList(Ty)

let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let shownThunk = Ashes.IO.write(usedThunk(0) + " ")

type Context =
    | owners: List((Int, Int, List(Str)))
    | slots: List(Int)
    | bare: Bool
    | skips: List(Bool)

type Reset =
    | id: Int
    | drops: List((Int, Ty, List(Int), List(Int), List(Int)))

let recursive ownerIn (p: Int) (owners: List((Int, Int, List(Str)))) =
    match owners with
        | [] -> (-1, [])
        | (slot, owner, binders) :: rest ->
            if slot == p
            then (owner, binders)
            else ownerIn(p)(rest)

let recursive dropsWith (context: Context) (preds: List((Int, Ty))) (temps: List(Int)) =
    match preds with
        | [] -> []
        | (p, ty) :: rest ->
            match ownerIn(p)(context.owners) with
                | (owner, binders) ->
                    (p, ty, if context.bare
                    then []
                    else context.slots, [owner], [Ashes.Collection.List.length(binders)]) :: dropsWith(context)(rest)(temps)

let recursive ownersOf (preds: List((Int, Ty))) =
    match preds with
        | [] -> []
        | (p, _ty) :: rest -> (p, p + 1, ["x"]) :: ownersOf(rest)

let dropsOf (preds: List((Int, Ty))) (temps: List(Int)) (n: Int) =
    match preds with
        | [] -> []
        | _ ->
            let owners = ownersOf(preds)
            in
                let bare = n > 10
                in
                    dropsWith(Context(owners = owners, slots = [Ashes.Collection.List.length(preds)], bare = bare, skips = if bare
                    then []
                    else [true, false]))(preds)(temps)

let schedule (n: Int) (resets: List(Reset)) =
    (let preds = [(7, TInt), (9, TList(TInt))]
    in
        let drops = dropsOf(preds)([1, 2])(n)
        in
            [n, n + 1]
            |> Ashes.Collection.List.length
            |> (given (k: Int) -> Reset(id = k, drops = drops))
            |> (given (reset: Reset) -> reset :: resets))

let recursive drive (i: Int) (resets: List(Reset)) =
    if i == 0
    then resets
    else
        resets
        |> schedule(i)
        |> drive(i - 1)

[]
|> drive(10)
|> Ashes.Collection.List.length
|> Ashes.IO.print
