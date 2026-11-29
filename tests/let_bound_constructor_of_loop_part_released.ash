// expect: 50
// A fixpoint loop indexes its table in a map each pass: a let-bound Some of a part of the table,
// stored into the map, holds that part without a retain of its own (the cell is an arena value the
// call copies), so every pass's index and table are released.
import Ashes.Collection.Map
import Ashes.Collection.Map.MapTree
type Own =
    | Borrowed
    | Consumed
    deriving {Eq}

let recursive promote (index: MapTree(Str, Maybe(List((Str, Own))))) (previous: List((Str, Own))) =
    match previous with
        | [] -> []
        | (param, Borrowed) :: rest -> (param, Borrowed) :: promote(index)(rest)
        | (param, Consumed) :: rest ->
            let own =
                match Map.getStr(param)(index) with
                    | Some(_found) -> Borrowed
                    | None ->
                        if Ashes.Text.byteLength(param) > 2
                        then Borrowed
                        else Consumed
            in (param, own) :: promote(index)(rest)

let recursive indexOf (table: List((Str, List((Str, Own))))) (index: MapTree(Str, Maybe(List((Str, Own))))) =
    match table with
        | [] -> index
        | (name, ownership) :: rest ->
            let entry =
                match Map.getStr(name)(index) with
                    | None -> Some(ownership)
                    | Some(_previous) -> None
            in
                index
                |> Map.setStr(name)(entry)
                |> indexOf(rest)

let recursive refine (funcs: List((Str, List(Str)))) (index: MapTree(Str, Maybe(List((Str, Own))))) (previous: List((Str, List((Str, Own))))) =
    match funcs with
        | [] -> []
        | (name, _params) :: restFuncs ->
            match previous with
                | (_name, ownership) :: restPrevious -> (name, promote(index)(ownership)) :: refine(restFuncs)(index)(restPrevious)
                | [] -> []

let recursive fixpoint (funcs: List((Str, List(Str)))) (table: List((Str, List((Str, Own))))) =
    (let index = indexOf(table)(Map.empty)
    in
        let next = refine(funcs)(index)(table)
        in
            if next == table
            then table
            else fixpoint(funcs)(next))

let recursive allConsumed (params: List(Str)) =
    match params with
        | [] -> []
        | param :: rest -> (param, Consumed) :: allConsumed(rest)

let recursive initial (funcs: List((Str, List(Str)))) =
    match funcs with
        | [] -> []
        | (name, params) :: rest -> (name, allConsumed(params)) :: initial(rest)

let recursive countOwn (table: List((Str, List((Str, Own))))) (n: Int) =
    match table with
        | [] -> n
        | (_name, ownership) :: rest -> countOwn(rest)(n + Ashes.Collection.List.length(ownership))

let recursive rounds (k: Int) (total: Int) =
    if k == 0
    then total
    else
        let funcs = [("f", ["a", "bb", "ccc"]), ("g", ["dddd", "e"])]
        in
            rounds(k - 1)(total + countOwn(funcs
            |> initial
            |> fixpoint(funcs))(0))

0
|> rounds(10)
|> Ashes.IO.print
