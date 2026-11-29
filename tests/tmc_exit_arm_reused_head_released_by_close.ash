// A tail-modulo-cons loop whose one exit arm conses its matched head onto the function's own
// recursive call, while the other arm is the chain's back edge: the arena cell's duplicate of its
// head goes to the owned slot the closing copy settles, so every record the loop reuses is released.
// expect: 3000
type Entry =
    | parameterName: Str
    | reachCount: Int

let recursive lookupCountOr (missing: Int) (entries: List(Entry)) (key: Str) =
    match entries with
        | [] -> missing
        | Entry { parameterName = name, reachCount = count } :: rest ->
            if name == key
            then count
            else lookupCountOr(missing)(rest)(key)

let recursive onto (left: List(Entry)) (right: List(Entry)) (added: List(Entry)) =
    match left with
        | [] -> added
        | (Entry { parameterName = name, reachCount = count } as entry) :: rest ->
            if lookupCountOr(-1)(right)(name) < 0
            then entry :: onto(rest)(right)(added)
            else Entry(parameterName = name, reachCount = count + 1) :: onto(rest)(right)(added)

let fresh (n: Int) (prefix: Str) = [Entry(parameterName = prefix + Ashes.Text.fromInt(n % 3), reachCount = 1)]

let recursive run (n: Int) (total: Int) =
    match n with
        | 0 -> total
        | _ ->
            let c =
                "y"
                |> fresh(n)
                |> onto(fresh(n)("x"))(fresh(n)("z"))
            in run(n - 1)(total + Ashes.Collection.List.length(c))

0
|> run(1500)
|> Ashes.Text.fromInt
|> Ashes.IO.print
