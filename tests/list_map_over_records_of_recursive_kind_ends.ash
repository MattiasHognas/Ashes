// expect: 300
// `Ashes.Collection.List.map` over records holding instruction lists of a recursive kind: map's
// builder `f(head) :: mapGo(tail)` is written as a `let recursive` inside `map`, and a reuse
// specialization of it kept a head built in the call's window the caller reclaims, so the cells
// were overwritten into a cycle and the program never ended. It is lowered as an ordinary function.
type Kind =
    | LoadConst(Int, Int)
    | Block(List(Kind), Maybe(Str))

type Instruction =
    | kind: Kind
    | line: Int

type Function =
    | label: Str
    | instructions: List(Instruction)

type ProgramGroup =
    | functions: List(Function)
    | context: Maybe(Str)

type State =
    | reversed: List(Instruction)
    | programState: ProgramGroup
    | span: Int

let emit (kind: Kind) (state: State) =
    match state with
        | State { reversed = instructions, span = span } ->
            let wrapped = Instruction(kind = kind, line = span)
            in state with reversed = wrapped :: instructions

let finishFunction (label: Str) (state: State) =
    match state with
        | State { reversed = instructions, programState = ProgramGroup { functions = functions } } ->
            let function = Function(label = label, instructions = instructions)
            in
                state
                |> (given (current: State) -> current with reversed = [])
                |> (given (current: State) ->
                    let group = current.programState
                    in current with programState = (group with functions = function :: functions))

let recursive lowerBody (n: Int) (state: State) =
    if n == 0
    then state
    else
        state
        |> (given (s: State) -> s with span = s.span + 1)
        |> emit(LoadConst(n)(n * 2))
        |> lowerBody(n - 1)

let recursive lowerFunctions (count: Int) (state: State) =
    if count == 0
    then state
    else
        state
        |> lowerBody(6)
        |> finishFunction("lambda_" + Ashes.Text.fromInt(count))
        |> lowerFunctions(count - 1)

let recursive relabel (instructions: List(Instruction)) =
    match instructions with
        | [] -> []
        | instruction :: rest -> instruction :: relabel(rest)

let optimizeFunction (function: Function) = function with instructions = relabel(function.instructions)

let recursive count (instructions: List(Instruction)) (total: Int) =
    match instructions with
        | [] -> total
        | Instruction { line = line } :: rest -> count(rest)(total + line % 3)

let recursive sizes (functions: List(Function)) (total: Int) =
    match functions with
        | [] -> total
        | Function { instructions = instructions } :: rest ->
            total
            |> count(instructions)
            |> sizes(rest)

let lowerProgram (count: Int) =
    match lowerFunctions(count)(State(reversed = [], programState = ProgramGroup(functions = [], context = Some("lib/")), span = 0)) with
        | State { programState = ProgramGroup { functions = functions } } -> functions

let optimized =
    50
    |> lowerProgram
    |> Ashes.Collection.List.map(given (f: Function) -> f)

0
|> sizes(optimized)
|> Ashes.Text.fromInt
|> Ashes.IO.print
