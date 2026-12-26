// expect: 400
import Ashes.Collection.Map
import Ashes.Collection.Map.MapTree
type Kind =
    | Load(Int, Int)
    | CallClosure(Int, Int, Int)
    | CallKnown(Int, Str, Int, Int, Bool)
    | Tagged(Str, Kind)

type Instruction =
    | instruction: Kind
    | location: Int

let intGet (key: Int) table = Ashes.Collection.Map.getInt(key)(table)

let recursive wordIndex (temp: Int) (depth: Int) =
    if depth > 8
    then None
    else
        if temp % 2 == 0
        then Some(temp / 2)
        else wordIndex(temp - 1)(depth + 1)

let recursive rewrite (knownWords: MapTree(Int, Str)) insts (next: Int) acc =
    match insts with
        | [] -> (Ashes.Collection.List.reverse(acc), next)
        | (Instruction { instruction = CallClosure(dest, closureTemp, argTemp), location = loc } as inst) :: tail ->
            let resolved =
                match wordIndex(closureTemp)(0) with
                    | Some(index) -> intGet(index)(knownWords)
                    | None -> None
            in
                match resolved with
                    | Some(label) ->
                        rewrite(knownWords)(tail)(next + 1)(
                            Instruction(instruction = false
                            |> CallKnown(dest)(label)(next)(argTemp)
                            |> Tagged(label), location = loc) :: Instruction(instruction = Load(next)(closureTemp), location = loc) :: acc
                        )
                    | None -> rewrite(knownWords)(tail)(next)(inst :: acc)
        | head :: tail -> rewrite(knownWords)(tail)(next)(head :: acc)

let recursive build (i: Int) (n: Int) acc =
    if i >= n
    then acc
    else build(i + 1)(n)(Instruction(instruction = CallClosure(i)(i * 2)(i), location = i) :: acc)

let recursive words (i: Int) (n: Int) table =
    if i >= n
    then table
    else
        table
        |> Ashes.Collection.Map.setInt(i)("lambda_" + Ashes.Text.fromInt(i))
        |> words(i + 1)(n)

let recursive total insts (k: Int) =
    match insts with
        | [] -> k
        | Instruction { instruction = Tagged(tag, CallKnown(_, label, _, _, _)) } :: tail -> total(tail)(k + Ashes.Text.byteLength(tag) + Ashes.Text.byteLength(label))
        | _ :: tail -> total(tail)(k + 1)

let run (n: Int) =
    match rewrite(words(0)(n)(Ashes.Collection.Map.empty))(build(0)(n)([]))(n)([]) with
        | (rewritten, next) -> total(rewritten)(next)

20
|> run
|> Ashes.Text.fromInt
|> Ashes.IO.print
