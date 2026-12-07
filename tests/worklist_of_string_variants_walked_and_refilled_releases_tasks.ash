// expect: 2
type WorkItem =
    | RootItem(Str)
    | EntryItem(Str)

let recursive entryTasks (directory: Str) (names: List(Str)) =
    match names with
        | [] -> []
        | name :: rest -> EntryItem(directory + "/" + name) :: entryTasks(directory)(rest)

let recursive walk (tasks: List(WorkItem)) (n: Int) =
    match tasks with
        | [] -> n
        | EntryItem(path) :: rest ->
            if Ashes.Text.startsWith(path)("src/App/")
            then walk(rest)(n + 1)
            else
                walk(entryTasks(path)(["Names.ash" + "", "Report.ash" + ""]))(n)
        | RootItem(_) :: rest -> walk(rest)(n)

let one (u: Int) = walk([EntryItem("src/" + "App")])(0)

let recursive go (i: Int) (n: Int) =
    if i == 0
    then n
    else go(i - 1)(n + one(i))

0
|> go(1)
|> Ashes.IO.print
