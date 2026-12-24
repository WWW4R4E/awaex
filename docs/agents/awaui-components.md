# AwAUI 组件速查（51 个组件族）

> 查具体控件用法时加载；样式一律按 `awaui-tailwind.md` 用 Tailwind 工具类，不写自定义 CSS。

| 组件 | 技术栈 | 包 | 验证过的片段 | 原始文档 |
| --- | --- | --- | --- | --- |
| **ScrollViewer & 内置元素** | Core | `AwAUI.UI` | `<div class="flex flex-col gap-3 overflow-y-auto h-full"><text class="font-semibold">Hello AwAUI</text></div>` | `/docs/layout.md` |
| **Headless 原语 (Focus, Popper, Layer, Virtualizer)** | Core | `AwAUI.Controls` | `<FocusScope Trapped="true"><DismissableLayer OnDismiss="Close">...</DismissableLayer></FocusScope>` | `/docs/controls/primitives/focus-scope.md` |
| **Fluent Buttons (Button, SplitButton, DropDownButton)** | Fluent | `AwAUI.Controls` | `<Button IsAccent="true" @onclick="OnApply">Apply</Button>` | `/docs/controls/fluent/buttons.md` |
| **DataGrid** | Fluent | `AwAUI.Controls.DataGrid` | `<DataGrid ItemsSource="@_rows" Columns="@_columns" CanUserSortColumns="true" />` | `/docs/controls/fluent/datagrid.md` |
| **ListBox, TreeView, ItemsControl & ItemsRepeater** | Fluent | `AwAUI.Controls` | `<TreeView Items="@_nodes" />` | `/docs/controls/fluent/listbox-treeview.md` |
| **TreeDataGrid** | Fluent | `AwAUI.Controls.DataGrid` | `<TreeDataGrid Source="@_treeSource" />` | `/docs/controls/fluent/treedatagrid.md` |
| **InfoBar, ProgressBar, ProgressRing, Expander & ToolTip** | Fluent | `AwAUI.Controls` | `<InfoBar Severity="InfoBarSeverity.Success" Title="Build succeeded" IsOpen="true" />` | `/docs/controls/fluent/infobar-progress.md` |
| **ComboBox, DatePicker, CalendarDatePicker & TimePicker** | Fluent | `AwAUI.Controls` | `<ComboBox ItemsSource="@_themes" @bind-SelectedIndex="_selectedIndex" />` | `/docs/controls/fluent/combobox-autocomplete.md` |
| **TextBox, MaskedTextBox, NumericUpDown & AutoCompleteBox** | Fluent | `AwAUI.Controls` | `<NumericUpDown Value="@_port" Minimum="1024" Maximum="65535" />` | `/docs/controls/fluent/textbox.md` |
| **DockPanel, RelativePanel, GridSplitter, Viewbox & Canvas** | Fluent | `AwAUI.Controls` | `<DockPanel><Border data-dock="top">Toolbar</Border><div>Workspace</div></DockPanel>` | `/docs/controls/fluent/panels.md` |
| **TabControl, SplitView, Menu & MenuFlyout** | Fluent | `AwAUI.Controls` | `<SplitView IsPaneOpen="true"><Pane>...</Pane><div>Workspace</div></SplitView>` | `/docs/controls/fluent/splitview-tabcontrol.md` |
| **Button** | Shadcn | `AwAUI.Shadcn` | `<Button Variant="ButtonVariant.Default" Size="ButtonSize.Default" @onclick="OnSave">Save changes</Button>` | `/docs/controls/shadcn/button.md` |
| **ButtonGroup** | Shadcn | `AwAUI.Shadcn` | `<ButtonGroup><Button Variant="ButtonVariant.Outline">Day</Button><Button Variant="ButtonVariant.Outline">Week</Button></ButtonGroup>` | `/docs/controls/shadcn/button.md` |
| **Toggle & ToggleGroup** | Shadcn | `AwAUI.Shadcn` | `<Toggle @bind-Pressed="_bold" Variant="ToggleVariant.Outline">Bold</Toggle>` | `/docs/controls/shadcn/toggle-group.md` |
| **AI Chat (Bubble, Message, Attachment, Questionnaire)** | Shadcn | `AwAUI.Shadcn` | `<MessageScroller><Message Align="MessageAlign.Start"><Bubble>Hello from AwAUI!</Bubble></Message></MessageScroller>` | `/docs/controls/shadcn/ai-chat.md` |
| **Table & DataTable** | Shadcn | `AwAUI.Shadcn` | `<DataTable Columns="@_columns" Rows="@_rows" />` | `/docs/controls/shadcn/data-table.md` |
| **Accordion, Collapsible & Carousel** | Shadcn | `AwAUI.Shadcn` | `<Accordion Collapsible="true"><AccordionItem Value="q1"><AccordionTrigger>Is AwAUI WebView?</AccordionTrigger><AccordionContent>No, 100% pure C#.</AccordionContent></AccordionItem></Accordion>` | `/docs/controls/shadcn/accordion-carousel.md` |
| **Badge & Avatar** | Shadcn | `AwAUI.Shadcn` | `<Badge Variant="BadgeVariant.Secondary">NativeAOT</Badge>` | `/docs/controls/shadcn/badge-avatar.md` |
| **CodeBlock & Kbd** | Shadcn | `AwAUI.Shadcn` | `<KbdGroup><Kbd>⌘</Kbd><Kbd>K</Kbd></KbdGroup>` | `/docs/controls/shadcn/code-block.md` |
| **Alert & Sonner (Toast)** | Shadcn | `AwAUI.Shadcn` | `<Alert Variant="AlertVariant.Default"><AlertTitle>NativeAOT Ready</AlertTitle><AlertDescription>Zero runtime reflection.</AlertDescription></Alert>` | `/docs/controls/shadcn/progress-skeleton.md` |
| **Progress, Skeleton & Spinner** | Shadcn | `AwAUI.Shadcn` | `<Progress Value="68" Class="w-64" />` | `/docs/controls/shadcn/progress-skeleton.md` |
| **Calendar & DatePicker** | Shadcn | `AwAUI.Shadcn` | `<DatePicker @bind-SelectedDate="_releaseDate" Placeholder="Pick a date" />` | `/docs/controls/shadcn/calendar-datepicker.md` |
| **Checkbox & RadioGroup** | Shadcn | `AwAUI.Shadcn` | `<Checkbox @bind-Checked="_agreed" />` | `/docs/controls/shadcn/checkbox.md` |
| **Combobox** | Shadcn | `AwAUI.Shadcn` | `<Combobox @bind-Value="_selected" Placeholder="Search stack..."><ComboboxItem Value="awaui">AwAUI</ComboboxItem><ComboboxEmpty>No results.</ComboboxEmpty></Combobox>` | `/docs/controls/shadcn/combobox.md` |
| **Form, Field & Label** | Shadcn | `AwAUI.Shadcn` | `<Field><Label For="name">Project name</Label><Input Id="name" @bind-Value="_name" /></Field>` | `/docs/controls/shadcn/form-validation.md` |
| **Input & InputGroup** | Shadcn | `AwAUI.Shadcn` | `<Input @bind-Value="_email" InputType="email" Placeholder="you@awaui.com" />` | `/docs/controls/shadcn/input.md` |
| **InputOTP** | Shadcn | `AwAUI.Shadcn` | `<InputOTP MaxLength="6" @bind-Value="_code" />` | `/docs/controls/shadcn/input-otp.md` |
| **Select & NativeSelect** | Shadcn | `AwAUI.Shadcn` | `<Select @bind-Value="_target"><SelectTrigger><SelectValue Placeholder="Select target" /></SelectTrigger><SelectContent><SelectItem Value="desktop">Desktop</SelectItem><SelectItem Value="harmony">HarmonyOS</SelectItem></SelectContent></Select>` | `/docs/controls/shadcn/select.md` |
| **Slider** | Shadcn | `AwAUI.Shadcn` | `<Slider Min="0" Max="100" Step="5" @bind-Value="_volume" />` | `/docs/controls/shadcn/slider.md` |
| **Switch** | Shadcn | `AwAUI.Shadcn` | `<Switch @bind-Checked="_darkMode" Size="SwitchSize.Default" />` | `/docs/controls/shadcn/switch.md` |
| **Textarea** | Shadcn | `AwAUI.Shadcn` | `<Textarea @bind-Value="_notes" Placeholder="Write release notes..." Class="min-h-24" />` | `/docs/controls/shadcn/textarea.md` |
| **Card** | Shadcn | `AwAUI.Shadcn` | `<Card Class="w-96"><CardHeader><CardTitle>Deployments</CardTitle><CardDescription>Production targets</CardDescription></CardHeader><CardContent><text>All healthy</text></CardContent></Card>` | `/docs/controls/shadcn/card.md` |
| **Empty & Item** | Shadcn | `AwAUI.Shadcn` | `<Empty><EmptyTitle>No projects yet</EmptyTitle><EmptyDescription>Create your first AwAUI app.</EmptyDescription></Empty>` | `/docs/controls/shadcn/card.md` |
| **Resizable** | Shadcn | `AwAUI.Shadcn` | `<ResizablePanelGroup><ResizablePanel>Sidebar</ResizablePanel><ResizableHandle /><ResizablePanel>Editor</ResizablePanel></ResizablePanelGroup>` | `/docs/controls/shadcn/resizable.md` |
| **ScrollArea** | Shadcn | `AwAUI.Shadcn` | `<ScrollArea Class="h-72 rounded-md border p-4">...</ScrollArea>` | `/docs/controls/shadcn/scroll-area.md` |
| **Separator & AspectRatio** | Shadcn | `AwAUI.Shadcn` | `<Separator Orientation="SeparatorOrientation.Horizontal" Class="my-4" />` | `/docs/controls/shadcn/card.md` |
| **Sidebar** | Shadcn | `AwAUI.Shadcn` | `<Sidebar><SidebarHeader>Workspace</SidebarHeader><SidebarContent>...</SidebarContent></Sidebar>` | `/docs/controls/shadcn/sidebar.md` |
| **Command** | Shadcn | `AwAUI.Shadcn` | `<Command><CommandInput Placeholder="Type a command..." /><CommandList><CommandItem OnSelect="OpenDocs">Open Docs</CommandItem></CommandList></Command>` | `/docs/controls/shadcn/command.md` |
| **DropdownMenu & ContextMenu** | Shadcn | `AwAUI.Shadcn` | `<DropdownMenu><DropdownMenuTrigger><Button>Actions</Button></DropdownMenuTrigger><DropdownMenuContent><DropdownMenuItem>Duplicate</DropdownMenuItem></DropdownMenuContent></DropdownMenu>` | `/docs/controls/shadcn/dropdown-context-menu.md` |
| **NavigationMenu, Menubar & Breadcrumb** | Shadcn | `AwAUI.Shadcn` | `<Breadcrumb><BreadcrumbList><BreadcrumbItem><BreadcrumbLink Href="/">Home</BreadcrumbLink></BreadcrumbItem></BreadcrumbList></Breadcrumb>` | `/docs/controls/shadcn/breadcrumb-pagination.md` |
| **Tabs** | Shadcn | `AwAUI.Shadcn` | `<Tabs DefaultValue="overview"><TabsList><TabsTrigger Value="overview">Overview</TabsTrigger><TabsTrigger Value="code">Code</TabsTrigger></TabsList><TabsContent Value="overview">...</TabsContent></Tabs>` | `/docs/controls/shadcn/tabs.md` |
| **Dialog & AlertDialog** | Shadcn | `AwAUI.Shadcn` | `<Dialog @bind-Open="_open"><DialogContent><DialogHeader><DialogTitle>Confirm deploy</DialogTitle></DialogHeader><DialogFooter><Button @onclick="Confirm">Deploy</Button></DialogFooter></DialogContent></Dialog>` | `/docs/controls/shadcn/dialog.md` |
| **Popover, HoverCard & Tooltip** | Shadcn | `AwAUI.Shadcn` | `<Tooltip><TooltipTrigger><Button Size="ButtonSize.Icon">?</Button></TooltipTrigger><TooltipContent>Press F12 for DevTools</TooltipContent></Tooltip>` | `/docs/controls/shadcn/popover-tooltip.md` |
| **Sheet & Drawer** | Shadcn | `AwAUI.Shadcn` | `<Sheet @bind-Open="_inspectorOpen"><SheetContent><SheetHeader><SheetTitle>Inspector</SheetTitle></SheetHeader></SheetContent></Sheet>` | `/docs/controls/shadcn/sheet-drawer.md` |
| **BarChart** | Charts | `AwAUI.Charts` | `<BarChart Series="@_sales" Categories="@_months" Mode="BarChartMode.Grouped" ShowValueLabels="true" />` | `/docs/controls/charts/bar-chart.md` |
| **CandlestickChart** | Charts | `AwAUI.Charts` | `<CandlestickChart Candles="@_candles" CandleWidthRatio="0.65f" ShowCrosshair="true" />` | `/docs/controls/charts/candlestick-chart.md` |
| **LineChart** | Charts | `AwAUI.Charts` | `<LineChart Series="@_metrics" Smooth="true" ShowGridLines="true" />` | `/docs/controls/charts/line-chart.md` |
| **PieChart** | Charts | `AwAUI.Charts` | `<PieChart Slices="@_distribution" InnerRadiusRatio="0.55f" />` | `/docs/controls/charts/pie-chart.md` |
| **ScatterChart** | Charts | `AwAUI.Charts` | `<ScatterChart Series="@_series" ShowGridLines="true" ShowCrosshair="true" />` | `/docs/controls/charts/scatter-chart.md` |
| **StreamingLineChart** | Charts | `AwAUI.Charts` | `<StreamingLineChart Series="@_channels" YMin="0" YMax="100" ShowGridLines="true" />` | `/docs/controls/charts/streaming-line-chart.md` |
| **Icon & LucideIcons** | Icons | `AwAUI.Icons.Lucide` | `<Icon Document="@LucideIcons.Search" Size="18px" Label="Search" />` | `/docs/controls/icons/lucide-icon.md` |
