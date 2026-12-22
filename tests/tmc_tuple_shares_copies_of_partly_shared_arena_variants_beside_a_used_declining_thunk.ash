// expect: used! 44240
// The same loop beside a used declining helper, called once, its result printed first.
// A tail-modulo-cons loop stores arena variants with string, list and variant fields that share some of their parts and not others in counted tuples, read after 1,000 further allocations.
let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let shownThunk = Ashes.IO.write(usedThunk(0) + " ")

type Ty =
    | TInt
    | TVar(Int)
    | TList(Ty)
    | TFun(List(Ty), Ty)
    | TNamed(Str, List(Ty))

type Context =
    | slots: List(Int)
    | label: Str
    | bare: Bool

let recursive weigh (ty: Ty) (acc: Int) =
    match ty with
        | TInt -> acc
        | TVar(n) -> acc + n
        | TList(inner) -> weigh(inner)(acc + 1)
        | TFun(arguments, result) -> weigh(result)(acc + 3 * Ashes.Collection.List.length(arguments))
        | TNamed(name, arguments) ->
            match arguments with
                | [] -> acc
                | first :: _ -> weigh(first)(acc + Ashes.Text.byteLength(name))

let recursive build (i: Int) (acc: List(Str)) =
    if i <= 0
    then acc
    else build(i - 1)(Ashes.Text.fromInt(i) :: acc)

let recursive measure (drops: List((Int, Ty, List(Int), List(Int)))) (total: Int) =
    match drops with
        | [] -> total
        | (p, ty, field, owners) :: rest -> measure(rest)(total + p + 7 * weigh(ty)(0) + Ashes.Collection.List.length(field) + Ashes.Collection.List.length(owners))

let recursive predsOf (k: Int) (acc: List((Int, Ty))) (prev: Ty) (other: Ty) =
    if k == 0
    then acc
    else
        let ty =
            if k % 3 == 0
            then TFun([prev, other, TVar(k)])(prev)
            else
                if k % 3 == 1
                then TNamed("n" + Ashes.Text.fromInt(k))([prev, prev])
                else TList(other)
        in predsOf(k - 1)((k, ty) :: acc)(ty)(prev)

let recursive dropsWith (context: Context) (preds: List((Int, Ty))) =
    match preds with
        | [] -> []
        | (p, ty) :: rest -> (p, ty, context.slots, [p + 1]) :: dropsWith(context)(rest)

let dropsOf (preds: List((Int, Ty))) (n: Int) = dropsWith(Context(slots = [n, Ashes.Collection.List.length(preds)], label = Ashes.Text.fromInt(n) + "-label", bare = n > 1000))(preds)

let recursive drive (i: Int) (acc: Int) =
    if i == 0
    then acc
    else
        let drops =
            dropsOf(predsOf(24)([])(TInt)(TVar(7)))(i)
        in
            let churn =
                []
                |> build(1000)
                |> Ashes.Collection.List.length
            in drive(i - 1)(acc + churn + measure(drops)(0))

0
|> drive(10)
|> Ashes.IO.print
