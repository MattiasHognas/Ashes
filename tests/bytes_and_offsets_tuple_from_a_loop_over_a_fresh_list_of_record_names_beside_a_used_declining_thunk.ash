// expect: used! sym10:5,sym9:4,sym8:4,sym7:4,sym6:4,sym5:4,sym4:4,sym3:4,sym2:4,sym1:4,|11|1000
type Imp =
    | symbolName: Str
    | symbolIndex: Int

let recursive importSymbolNames imports =
    match imports with
        | [] -> []
        | Imp { symbolName = symbolName } :: rest -> symbolName :: importSymbolNames(rest)

let size bytes text = (Ashes.Byte.appendByte(bytes)(0u8), Ashes.Text.byteLength(text))

let recursive go names bytes offsetsAcc =
    match names with
        | [] -> (bytes, offsetsAcc)
        | name :: rest ->
            match size(bytes)(name) with
                | (next, offset) -> go(rest)(next)((name, offset) :: offsetsAcc)

let recursive mk n acc =
    if n == 0
    then acc
    else mk(n - 1)(Imp(symbolName = "sym" + Ashes.Text.fromInt(n), symbolIndex = n) :: acc)

let recursive render offsets =
    match offsets with
        | [] -> ""
        | (name, offset) :: rest -> name + ":" + Ashes.Text.fromInt(offset) + "," + render(rest)

let recursive noise n acc =
    if n == 0
    then acc
    else
        noise(n - 1)(acc + Ashes.Text.byteLength("noise" + Ashes.Text.fromInt(n)) - 4 - Ashes.Text.byteLength(Ashes.Text.fromInt(n)))

let run imports =
    match go(importSymbolNames(imports))(Ashes.Byte.singleton(0u8))([]) with
        | (bytes, offsets) ->
            render(offsets) + "|" + Ashes.Text.fromInt(Ashes.Byte.length(bytes))

let thunk f =
    given (x: Str) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let text =
    []
    |> mk(10)
    |> run

let churn = noise(1000)(0)

Ashes.IO.print(usedThunk + " " + text + "|" + Ashes.Text.fromInt(churn))
